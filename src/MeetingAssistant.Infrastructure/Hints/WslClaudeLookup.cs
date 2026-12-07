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
/// обычно добавляет профиль. Профиль может печатать своё, поэтому ответ - две последние строки. Ищется файл
/// (<c>type -P</c>), а не функция или псевдоним профиля с тем же именем: окно запускает <c>claude</c> через
/// <c>wsl.exe -e</c> по пути, мимо профиля.
/// </remarks>
public static class WslClaudeLookup
{
    public const string NotFoundCode = "Claude.WslNotFound";

    private const string Script = """printf '\n%s\n%s\n' "$WSL_DISTRO_NAME" "$(type -P claude)" """;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public static Task<Result<ClaudeLocation>> Find(CancellationToken cancellationToken) =>
        Find(ClaudeCommand.WslProgram, Limit, cancellationToken);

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
        // Срезается только перевод строки за путём: пустой путь (claude нет) - тоже строка ответа.
        string answer = output.Replace("\r", string.Empty, StringComparison.Ordinal);
        string[] lines = (answer.EndsWith('\n') ? answer[..^1] : answer).Split('\n');
        string distribution = lines.Length >= 2 ? lines[^2].Trim() : string.Empty;
        string path = lines[^1].Trim();

        if (distribution.Length == 0)
        {
            return NotFound(error.Trim().Length > 0 ? error.Trim() : "WSL не назвал дистрибутив.");
        }

        return path.StartsWith('/')
            ? Result.Success(new ClaudeLocation(path, distribution))
            : NotFound($"в {distribution} нет claude в PATH.");
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Процесс уже вышел.
        }
    }

    private static Result<ClaudeLocation> NotFound(string reason) => Result.Failure<ClaudeLocation>(new Error(NotFoundCode, reason));
}
