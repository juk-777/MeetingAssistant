using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MeetingAssistant.Application.Meetings.Interview;

namespace MeetingAssistant.Infrastructure.Hints;

/// <summary>
/// Где запускать <c>claude</c>.
/// </summary>
/// <param name="Path">Путь к <c>claude</c>: в ОС или, с <paramref name="WslDistribution"/>, внутри WSL;
/// <see langword="null"/> - <c>claude</c> из <c>PATH</c>.</param>
/// <param name="WslDistribution">Дистрибутив WSL; <see langword="null"/> - <c>claude</c> самой ОС.</param>
public sealed record ClaudeLocation(string? Path, string? WslDistribution);

/// <summary>
/// Быстрая подсказка - один вызов <c>claude -p</c> без инструментов, MCP, настроек и сессии, ответ потоком
/// (<c>docs/decisions.md</c>, «Режим собеседования»).
/// </summary>
/// <remarks>
/// Правила роли идут файлом (<c>--system-prompt-file</c>): заметки бывают в десятки КБ, а командная строка Windows
/// ограничена. Для <c>claude</c> в WSL путь файла переводится в путь WSL; снимок экрана идёт во входе вызова, а не
/// путём.
/// </remarks>
public sealed class ClaudeHintModel : IHintModel
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);
    private const int ErrorLength = 2000;

    private readonly Lock _gate = new();
    private readonly ClaudeLocation _location;
    private readonly string _wslProgram;
    private Task<string>? _wslTemp;

    public ClaudeHintModel(ClaudeLocation location)
        : this(location, ClaudeCommand.WslProgram)
    {
    }

    /// <param name="location">Где запускать <c>claude</c>.</param>
    /// <param name="wslProgram">Программа WSL: в тестах - заглушка вместо <c>wsl.exe</c>.</param>
    internal ClaudeHintModel(ClaudeLocation location, string wslProgram)
    {
        _location = location;
        _wslProgram = wslProgram;
    }

    public async IAsyncEnumerable<string> Stream(HintRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string rules = Path.Combine(Path.GetTempPath(), $"meeting-hint-{Guid.NewGuid():N}.md");
        await File.WriteAllTextAsync(rules, request.Rules, Utf8WithoutBom, cancellationToken);

        try
        {
            string rulesArgument = _location.WslDistribution is null
                ? rules
                : $"{await WslTemp(cancellationToken)}/{Path.GetFileName(rules)}";
            using Process process = Start(ClaudeCommand.Build(_location, request, rulesArgument, _wslProgram));

            try
            {
                Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
                await process.StandardInput.WriteAsync(ClaudeCommand.Input(request).AsMemory(), cancellationToken);
                process.StandardInput.Close();

                bool answered = false;

                while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
                {
                    if (StreamJsonText.Delta(line) is { Length: > 0 } delta)
                    {
                        answered = true;
                        yield return delta;
                    }
                }

                await process.WaitForExitAsync(cancellationToken);

                if (!answered)
                {
                    string text = (await error).Trim();
                    throw new HintModelException(text.Length <= ErrorLength ? text : text[..ErrorLength]);
                }
            }
            finally
            {
                Kill(process);
            }
        }
        finally
        {
            File.Delete(rules);
        }
    }

    private static Process Start(ProcessStartInfo start)
    {
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.StandardInputEncoding = Utf8WithoutBom;
        start.StandardOutputEncoding = Encoding.UTF8;
        start.StandardErrorEncoding = Encoding.UTF8;

        try
        {
            return Process.Start(start) ?? throw new HintModelException($"{start.FileName} не запустился.");
        }
        catch (Win32Exception exception)
        {
            throw new HintModelException($"{start.FileName} не запустился: {exception.Message}", exception);
        }
    }

    // Недочитанный ответ (обрыв новым поводом, закрытие окна) - процесс гасится целиком: через WSL это wsl.exe и claude
    // внутри.
    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Процесс уже вышел.
        }
    }

    // Каталог временных файлов в форме WSL - один раз на модель: перевод - ещё один запуск wsl.exe.
    private Task<string> WslTemp(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_wslTemp is null || _wslTemp.IsFaulted || _wslTemp.IsCanceled)
            {
                _wslTemp = TranslateToWsl(Path.GetTempPath().TrimEnd('\\', '/'), cancellationToken);
            }

            return _wslTemp;
        }
    }

    private async Task<string> TranslateToWsl(string path, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(_wslProgram);

        foreach (string argument in ClaudeCommand.WslPathArguments(_location.WslDistribution!, path))
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Start(start);
        process.StandardInput.Close();
        string translated = (await process.StandardOutput.ReadToEndAsync(cancellationToken)).Trim();
        await process.WaitForExitAsync(cancellationToken);

        return translated.Length > 0
            ? translated
            : throw new HintModelException($"wslpath не перевёл {path}: {(await process.StandardError.ReadToEndAsync(cancellationToken)).Trim()}");
    }
}

/// <summary>
/// Командная строка и вход вызова <c>claude</c>.
/// </summary>
internal static class ClaudeCommand
{
    public const string WslProgram = "wsl.exe";

    public static ProcessStartInfo Build(ClaudeLocation location, HintRequest request, string rulesPath, string wslProgram = WslProgram)
    {
        ProcessStartInfo start;

        if (location.WslDistribution is { } distribution)
        {
            start = new ProcessStartInfo(wslProgram);
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add(distribution);
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(location.Path ?? "claude");
        }
        else
        {
            start = new ProcessStartInfo(location.Path ?? "claude");
        }

        string[] arguments =
        [
            "-p", "--model", request.Model, "--effort", "low", "--tools", string.Empty, "--strict-mcp-config",
            "--setting-sources", string.Empty, "--disable-slash-commands", "--no-session-persistence",
            "--system-prompt-file", rulesPath,
        ];

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (request.ImagePath is not null)
        {
            start.ArgumentList.Add("--input-format");
            start.ArgumentList.Add("stream-json");
        }

        foreach (string argument in (string[])["--output-format", "stream-json", "--verbose", "--include-partial-messages"])
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    public static IReadOnlyList<string> WslPathArguments(string distribution, string path) =>
        ["-d", distribution, "-e", "wslpath", "-u", path];

    /// <summary>
    /// Вход вызова: текст запроса, а со снимком - строка <c>stream-json</c> с картинкой и текстом запроса.
    /// </summary>
    public static string Input(HintRequest request)
    {
        if (request.ImagePath is null)
        {
            return request.Prompt;
        }

        using var buffer = new MemoryStream();

        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("type", "user");
            json.WriteStartObject("message");
            json.WriteString("role", "user");
            json.WriteStartArray("content");
            json.WriteStartObject();
            json.WriteString("type", "image");
            json.WriteStartObject("source");
            json.WriteString("type", "base64");
            json.WriteString("media_type", "image/png");
            json.WriteBase64String("data", File.ReadAllBytes(request.ImagePath));
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteStartObject();
            json.WriteString("type", "text");
            json.WriteString("text", request.Prompt);
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }
}

/// <summary>
/// Текст ответа из потока <c>--output-format stream-json --include-partial-messages</c>.
/// </summary>
internal static class StreamJsonText
{
    /// <summary>
    /// Текст строки-дельты (<c>stream_event</c> → <c>content_block_delta</c> → <c>text_delta</c>); у других строк -
    /// <see langword="null"/>.
    /// </summary>
    public static string? Delta(string line)
    {
        if (!line.Contains("text_delta", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;

            return root.ValueKind == JsonValueKind.Object
                && Text(root, "type") == "stream_event"
                && root.TryGetProperty("event", out JsonElement streamEvent)
                && streamEvent.ValueKind == JsonValueKind.Object
                && streamEvent.TryGetProperty("delta", out JsonElement delta)
                && delta.ValueKind == JsonValueKind.Object
                && Text(delta, "type") == "text_delta"
                    ? Text(delta, "text")
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
