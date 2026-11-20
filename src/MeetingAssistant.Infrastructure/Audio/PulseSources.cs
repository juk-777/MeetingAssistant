using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MeetingAssistant.Infrastructure.Audio;

/// <summary>
/// <see cref="IPulseSources"/> на асинхронном API <c>libpulse.so.0</c>: свой главный цикл, контекст, два запроса.
/// </summary>
/// <remarks>
/// Проверяется только живым проходом. Из структур библиотеки читаются только поля до первой структуры переменной
/// длины: имя и описание источника, имена устройств по умолчанию у сервера — их смещения не зависят от версии
/// заголовков.
/// </remarks>
internal sealed unsafe partial class PulseSources : IPulseSources
{
    private const string Library = "libpulse.so.0";

    private const int ContextNoAutospawn = 1;
    private const int ContextReady = 4;
    private const int ContextFailed = 5;
    private const int ContextTerminated = 6;
    private const int OperationRunning = 0;

    // pa_server_info: четыре указателя, pa_sample_spec (12 байт) с выравниванием до 8, затем default_sink_name и
    // default_source_name.
    private const int DefaultSinkOffset = 48;
    private const int DefaultSourceOffset = 56;

    // pa_source_info: name, index (uint32, выравнивание до 8), description.
    private const int SourceDescriptionOffset = 16;

    public bool TryList([NotNullWhen(true)] out PulseServer? server, out string error)
    {
        server = null;

        if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad(Library, out _))
        {
            error = $"нет {Library}";
            return false;
        }

        nint mainloop = MainloopNew();
        nint context = ContextNew(MainloopGetApi(mainloop), "meeting");
        var collected = new Collected();
        GCHandle handle = GCHandle.Alloc(collected);

        try
        {
            if (ContextConnect(context, null, ContextNoAutospawn, 0) < 0 || !WaitReady(mainloop, context))
            {
                error = Describe(ContextErrno(context));
                return false;
            }

            nint userdata = GCHandle.ToIntPtr(handle);
            Wait(mainloop, ContextGetServerInfo(context, &OnServerInfo, userdata));
            Wait(mainloop, ContextGetSourceInfoList(context, &OnSourceInfo, userdata));

            server = new PulseServer(collected.DefaultSource, collected.DefaultSink, collected.Sources);
            error = string.Empty;
            return true;
        }
        finally
        {
            handle.Free();
            ContextDisconnect(context);
            ContextUnref(context);
            MainloopFree(mainloop);
        }
    }

    private static bool WaitReady(nint mainloop, nint context)
    {
        while (true)
        {
            int state = ContextGetState(context);

            if (state == ContextReady)
            {
                return true;
            }

            if (state is ContextFailed or ContextTerminated || MainloopIterate(mainloop, 1, out _) < 0)
            {
                return false;
            }
        }
    }

    private static void Wait(nint mainloop, nint operation)
    {
        if (operation == 0)
        {
            return;
        }

        while (OperationGetState(operation) == OperationRunning && MainloopIterate(mainloop, 1, out _) >= 0)
        {
        }

        OperationUnref(operation);
    }

    private static string Describe(int code) => Marshal.PtrToStringUTF8(StrError(code)) ?? $"ошибка {code}";

    private static string Text(nint info, int offset) =>
        Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(info, offset)) ?? string.Empty;

    private static Collected From(nint userdata) => (Collected)GCHandle.FromIntPtr(userdata).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnServerInfo(nint context, nint info, nint userdata)
    {
        if (info == 0)
        {
            return;
        }

        Collected collected = From(userdata);
        collected.DefaultSink = Text(info, DefaultSinkOffset);
        collected.DefaultSource = Text(info, DefaultSourceOffset);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSourceInfo(nint context, nint info, int endOfList, nint userdata)
    {
        if (endOfList != 0 || info == 0)
        {
            return;
        }

        From(userdata).Sources.Add(new PulseSource(Text(info, 0), Text(info, SourceDescriptionOffset)));
    }

    [LibraryImport(Library, EntryPoint = "pa_mainloop_new")]
    private static partial nint MainloopNew();

    [LibraryImport(Library, EntryPoint = "pa_mainloop_get_api")]
    private static partial nint MainloopGetApi(nint mainloop);

    [LibraryImport(Library, EntryPoint = "pa_mainloop_iterate")]
    private static partial int MainloopIterate(nint mainloop, int block, out int result);

    [LibraryImport(Library, EntryPoint = "pa_mainloop_free")]
    private static partial void MainloopFree(nint mainloop);

    [LibraryImport(Library, EntryPoint = "pa_context_new", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ContextNew(nint api, string name);

    [LibraryImport(Library, EntryPoint = "pa_context_connect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int ContextConnect(nint context, string? server, int flags, nint spawnApi);

    [LibraryImport(Library, EntryPoint = "pa_context_get_state")]
    private static partial int ContextGetState(nint context);

    [LibraryImport(Library, EntryPoint = "pa_context_errno")]
    private static partial int ContextErrno(nint context);

    [LibraryImport(Library, EntryPoint = "pa_context_disconnect")]
    private static partial void ContextDisconnect(nint context);

    [LibraryImport(Library, EntryPoint = "pa_context_unref")]
    private static partial void ContextUnref(nint context);

    [LibraryImport(Library, EntryPoint = "pa_context_get_server_info")]
    private static partial nint ContextGetServerInfo(
        nint context,
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback,
        nint userdata);

    [LibraryImport(Library, EntryPoint = "pa_context_get_source_info_list")]
    private static partial nint ContextGetSourceInfoList(
        nint context,
        delegate* unmanaged[Cdecl]<nint, nint, int, nint, void> callback,
        nint userdata);

    [LibraryImport(Library, EntryPoint = "pa_operation_get_state")]
    private static partial int OperationGetState(nint operation);

    [LibraryImport(Library, EntryPoint = "pa_operation_unref")]
    private static partial void OperationUnref(nint operation);

    // Строка принадлежит библиотеке и не освобождается.
    [LibraryImport(Library, EntryPoint = "pa_strerror")]
    private static partial nint StrError(int error);

    private sealed class Collected
    {
        public string DefaultSource { get; set; } = string.Empty;

        public string DefaultSink { get; set; } = string.Empty;

        public List<PulseSource> Sources { get; } = [];
    }
}
