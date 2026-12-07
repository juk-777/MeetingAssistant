using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Infrastructure.Hints;

/// <summary>
/// <c>claude</c> в WSL для окна в Windows: дистрибутив по умолчанию и полный путь <c>claude</c> в нём.
/// </summary>
/// <remarks>
/// Путь ищет интерактивный bash со входом: <c>wsl.exe -e</c> профиля не читает, а каталог <c>claude</c> в <c>PATH</c>
/// обычно добавляет профиль. Профиль может печатать своё, поэтому ответ идёт за строкой-меткой; свои отказы
/// (нет дистрибутива, WSL выключен) <c>wsl.exe</c> пишет в тот же поток вывода, без метки. Ищется файл
/// (<c>type -aP</c>), а не функция или псевдоним профиля с тем же именем: окно запускает <c>claude</c> через
/// <c>wsl.exe -e</c> по пути, мимо профиля. Файл на дисках Windows (<c>/mnt/…</c>, из <c>PATH</c> Windows) - это
/// <c>claude</c> самой Windows со своими настройками, он пропускается, даже если стоит в <c>PATH</c> раньше.
/// </remarks>
public static class WslClaudeLookup
{
    public const string NotFoundCode = "Claude.WslNotFound";

    private const string Marker = "meeting-wsl-claude";

    private const string Script = $"""printf '\n%s\n%s\n' {Marker} "$WSL_DISTRO_NAME"; type -aP claude; true""";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public static Task<Result<ClaudeLocation>> Find() => Find(ClaudeCommand.WslProgram, Limit, CancellationToken.None);

    /// <param name="wslProgram">Программа WSL: в тестах - заглушка вместо <c>wsl.exe</c>.</param>
    /// <param name="limit">Сколько ждать ответа WSL.</param>
    /// <param name="cancellationToken">Отмена поиска.</param>
    internal static async Task<Result<ClaudeLocation>> Find(string wslProgram, TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(wslProgram)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // Свои сообщения (нет дистрибутива, WSL выключен) wsl.exe иначе пишет в UTF-16.
        start.Environment["WSL_UTF8"] = "1";

        foreach (string argument in (string[])["-e", "bash", "-lic", Script])
        {
            start.ArgumentList.Add(argument);
        }

        Process process;

        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException($"{wslProgram} не запустился.");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return NotFound($"{wslProgram} не запустился: {exception.Message}");
        }

        using (process)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(limit);
            process.StandardInput.Close();
            Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);

            try
            {
                string output = await process.StandardOutput.ReadToEndAsync(deadline.Token);
                await process.WaitForExitAsync(deadline.Token);
                return Parse(output, await error);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Kill(process);
                return NotFound($"WSL не ответил за {limit.TotalSeconds:0} с.");
            }
        }
    }

    private static Result<ClaudeLocation> Parse(string output, string error)
    {
        string[] lines = output.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        int marker = Array.LastIndexOf(lines, Marker);

        if (marker < 0 || marker + 1 >= lines.Length)
        {
            string reason = $"{output.Trim()}\n{error.Trim()}".Trim();
            return NotFound(reason.Length > 0 ? reason : "WSL не ответил ничего.");
        }

        string distribution = lines[marker + 1].Trim();

        if (distribution.Length == 0)
        {
            return NotFound("WSL не назвал дистрибутив.");
        }

        // Относительный путь (каталог в PATH без корня) wsl.exe -e запустил бы из своего каталога, а не из найденного.
        string[] paths = [.. lines.Skip(marker + 2).Select(line => line.Trim()).Where(line => line.StartsWith('/'))];

        if (paths.FirstOrDefault(path => !path.StartsWith("/mnt/", StringComparison.Ordinal)) is { } linux)
        {
            return Result.Success(new ClaudeLocation(linux, distribution));
        }

        return paths.Length > 0
            ? NotFound($"в {distribution} нашёлся только claude Windows ({paths[0]}), внутри WSL он не годится.")
            : NotFound($"в {distribution} нет claude в PATH.");
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // Процесс уже вышел или не даётся: поиск всё равно кончается отказом по сроку.
        }
    }

    private static Result<ClaudeLocation> NotFound(string reason) => Result.Failure<ClaudeLocation>(new Error(NotFoundCode, reason));
}
