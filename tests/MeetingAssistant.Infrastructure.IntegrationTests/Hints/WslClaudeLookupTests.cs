using System.Diagnostics;
using System.Text;
using MeetingAssistant.Infrastructure.Hints;
using MeetingAssistant.SharedKernel;
using Shouldly;

namespace MeetingAssistant.Infrastructure.IntegrationTests.Hints;

public sealed class WslClaudeLookupTests : IDisposable
{
    private const string NotLinux = "Заглушка wsl.exe - скрипт bash.";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly string _directory = Directory.CreateTempSubdirectory("ma-wsl-").FullName;

    public WslClaudeLookupTests()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.WriteAllText(Stub("wsl"), """
            #!/usr/bin/env bash
            dir=$(dirname "$0")
            printf '%s\n' "$@" > "$dir/args"
            printf '%s\n' "$WSL_UTF8" > "$dir/utf8"
            case $(cat "$dir/mode") in
                found) echo "привет из профиля"; printf '\nmeeting-wsl-claude\nUbuntu\n/home/u/.local/bin/claude\n' ;;
                profile) export HOME="$dir/home" WSL_DISTRO_NAME=Ubuntu; shift; exec "$@" ;;
                none) printf '\nmeeting-wsl-claude\nUbuntu\n\n' ;;
                relative) printf '\nmeeting-wsl-claude\nUbuntu\nbin/claude\n' ;;
                windows) printf '\nmeeting-wsl-claude\nUbuntu\n/mnt/c/Users/u/AppData/Roaming/npm/claude\n' ;;
                windowsfirst) printf '\nmeeting-wsl-claude\nUbuntu\n/mnt/c/Users/u/AppData/Roaming/npm/claude\n/home/u/.local/bin/claude\n' ;;
                nodistro) printf '\nmeeting-wsl-claude\n\n/home/u/.local/bin/claude\n' ;;
                broken) printf 'Отсутствует распределение с указанным именем.\nКод ошибки: Wsl/Service/WSL_E_DISTRO_NOT_FOUND\n'; exit 255 ;;
                hang) echo $$ > "$dir/pid"; exec sleep 30 ;;
            esac
            """.ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));
        File.SetUnixFileMode(Stub("wsl"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Find_WhenClaudeInPath_GivesDistributionAndPathAfterProfileOutput()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        Result<ClaudeLocation> found = await Find("found", Limit);

        found.Value.ShouldBe(new ClaudeLocation("/home/u/.local/bin/claude", "Ubuntu"));
        File.ReadAllLines(Stub("args")).Take(3).ShouldBe(["-e", "bash", "-lic"]);
        File.ReadAllText(Stub("utf8")).Trim().ShouldBe("1");
    }

    [Fact]
    public async Task Find_WhenProfileWrapsClaudeInFunction_GivesFileFromProfilePath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        string home = Stub("home");
        Directory.CreateDirectory(Path.Combine(home, "bin"));
        await File.WriteAllTextAsync(Path.Combine(home, ".profile"), "PATH=\"$HOME/bin:$PATH\"\n. \"$HOME/.bashrc\"\n", Token);
        await File.WriteAllTextAsync(Path.Combine(home, ".bashrc"), "claude() { command claude --resume \"$@\"; }\n", Token);
        string claude = Path.Combine(home, "bin", "claude");
        await File.WriteAllTextAsync(claude, "#!/bin/sh\n", Token);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(claude, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        (await Find("profile", Limit)).Value.ShouldBe(new ClaudeLocation(claude, "Ubuntu"));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("relative")]
    public async Task Find_WhenNoClaudeFile_FailsNamingDistribution(string mode)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        Result<ClaudeLocation> found = await Find(mode, Limit);

        found.Error.Code.ShouldBe(WslClaudeLookup.NotFoundCode);
        found.Error.Description.ShouldBe("в Ubuntu нет claude в PATH.");
    }

    [Fact]
    public async Task Find_WhenWslFails_GivesItsMessage()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        (await Find("broken", Limit)).Error.Description.ShouldBe(
            "Отсутствует распределение с указанным именем.\nКод ошибки: Wsl/Service/WSL_E_DISTRO_NOT_FOUND");
    }

    [Fact]
    public async Task Find_WhenOnlyWindowsClaudeInPath_FailsInsteadOfOfferingIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        (await Find("windows", Limit)).Error.Description.ShouldBe(
            "в Ubuntu нашёлся только claude Windows (/mnt/c/Users/u/AppData/Roaming/npm/claude), внутри WSL он не годится.");
    }

    [Fact]
    public async Task Find_WhenWindowsClaudeComesFirstInPath_TakesLinuxOne()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        (await Find("windowsfirst", Limit)).Value.ShouldBe(new ClaudeLocation("/home/u/.local/bin/claude", "Ubuntu"));
    }

    [Fact]
    public async Task Find_WhenDistributionNameEmpty_Fails()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);

        (await Find("nodistro", Limit)).Error.Description.ShouldBe("WSL не назвал дистрибутив.");
    }

    [Fact]
    public async Task Find_WhenWslHangs_GivesUpAtLimitAndKillsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        var clock = Stopwatch.StartNew();

        Result<ClaudeLocation> found = await Find("hang", TimeSpan.FromSeconds(1));

        found.Error.Description.ShouldBe("WSL не ответил за 1 с.");
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
        int pid = int.Parse(File.ReadAllText(Stub("pid")).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        // Убитый процесс среда .NET дожидается сама, но не мгновенно: запись в /proc держится до этого.
        using var reaped = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (Directory.Exists($"/proc/{pid}") && !reaped.IsCancellationRequested)
        {
            await Task.Delay(50, Token);
        }

        Directory.Exists($"/proc/{pid}").ShouldBeFalse();
    }

    [Fact]
    public async Task Find_WhenWslMissing_FailsInsteadOfThrowing()
    {
        Result<ClaudeLocation> found = await WslClaudeLookup.Find(Stub("нет-такого"), Limit, Token);

        found.Error.Description.ShouldStartWith($"{Stub("нет-такого")} не запустился");
    }

    private async Task<Result<ClaudeLocation>> Find(string mode, TimeSpan limit)
    {
        await File.WriteAllTextAsync(Stub("mode"), mode, Token);
        return await WslClaudeLookup.Find(Stub("wsl"), limit, Token);
    }

    private string Stub(string name) => Path.Combine(_directory, name);
}
