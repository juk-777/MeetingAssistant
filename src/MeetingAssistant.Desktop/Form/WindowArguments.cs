using System.Globalization;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Аргументы окна: заполняют форму, но запись не запускают. Ключи режима и экрана передаёт только «Новая встреча»
/// следующему окну; <c>meeting-start</c> передаёт имя, словарь, метку сессии и место <c>claude</c>.
/// </summary>
/// <param name="Name">Имя встречи.</param>
/// <param name="Glossary">Файл словаря.</param>
/// <param name="Screen">Снимать экран; <see langword="null"/> — не снимать.</param>
/// <param name="Session">
/// Метка сессии, открывшей окно (<c>meeting-start</c>): идёт в окна «Новой встречи» и в отметки, по которым сессия
/// находит следующую встречу этого окна; <see langword="null"/> - окно открыто не сессией.
/// </param>
internal sealed record WindowArguments(string? Name, string? Glossary, ScreenArgument? Screen, string? Session = null)
{
    public const string InvalidCode = "Window.InvalidArguments";

    public const string Usage =
        "meeting-window [--name <имя>] [--glossary <файл>] [--session <метка>] [--mode candidate|interviewer] " +
        "[--context <строка>] [--notes <файл>]… [--model <модель>] [--screen-model <модель>] [--screen [<монитор>]] " +
        "[--claude <путь>] [--claude-wsl <дистрибутив>]";

    /// <summary>
    /// Режим собеседования; <see langword="null"/> - рабочая встреча.
    /// </summary>
    public InterviewRole? Mode { get; init; }

    public string? Context { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];

    public string? HintModel { get; init; }

    public string? ScreenModel { get; init; }

    /// <summary>
    /// Путь к <c>claude</c>: с <see cref="ClaudeWsl"/> - внутри WSL, без него - в ОС.
    /// </summary>
    public string? ClaudePath { get; init; }

    /// <summary>
    /// Дистрибутив WSL, где запускать <c>claude</c>.
    /// </summary>
    public string? ClaudeWsl { get; init; }

    public static Result<WindowArguments> Parse(IReadOnlyList<string> args)
    {
        var arguments = new WindowArguments(null, null, null);
        List<string> notes = [];

        for (int i = 0; i < args.Count; i++)
        {
            string? value = i + 1 < args.Count ? args[i + 1] : null;

            switch (args[i])
            {
                case "--name" when value is not null:
                    arguments = arguments with { Name = value };
                    i++;
                    break;
                case "--glossary" when value is not null:
                    arguments = arguments with { Glossary = value };
                    i++;
                    break;
                case "--screen":
                    int? monitor = null;

                    if (value is not null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                    {
                        monitor = number;
                        i++;
                    }

                    arguments = arguments with { Screen = new ScreenArgument(monitor) };
                    break;
                case "--session" when value is not null:
                    arguments = arguments with { Session = value };
                    i++;
                    break;
                case "--mode" when value is not null:
                    if (ParseMode(value) is not { } mode)
                    {
                        return Result.Failure<WindowArguments>(new Error(InvalidCode, $"Режим «{value}» не знаю: есть candidate и interviewer. {Usage}"));
                    }

                    arguments = arguments with { Mode = mode };
                    i++;
                    break;
                case "--context" when value is not null:
                    arguments = arguments with { Context = value };
                    i++;
                    break;
                case "--notes" when value is not null:
                    notes.Add(value);
                    i++;
                    break;
                case "--model" when value is not null:
                    arguments = arguments with { HintModel = value };
                    i++;
                    break;
                case "--screen-model" when value is not null:
                    arguments = arguments with { ScreenModel = value };
                    i++;
                    break;
                case "--claude" when value is not null:
                    arguments = arguments with { ClaudePath = value };
                    i++;
                    break;
                case "--claude-wsl" when value is not null:
                    arguments = arguments with { ClaudeWsl = value };
                    i++;
                    break;
                default:
                    return Result.Failure<WindowArguments>(new Error(InvalidCode, $"Аргумент «{args[i]}» не знаю. {Usage}"));
            }
        }

        return Result.Success(arguments with { Notes = notes });
    }

    /// <summary>
    /// Аргументы командной строки, которые <see cref="Parse"/> разберёт в те же значения.
    /// </summary>
    public IReadOnlyList<string> Format()
    {
        List<string> args = [];
        Add(args, "--name", Name);
        Add(args, "--glossary", Glossary);

        if (Screen is not null)
        {
            args.Add("--screen");

            if (Screen.Monitor is { } monitor)
            {
                args.Add(monitor.ToString(CultureInfo.InvariantCulture));
            }
        }

        Add(args, "--session", Session);
        Add(args, "--mode", Mode is { } mode ? FormatMode(mode) : null);
        Add(args, "--context", Context);

        foreach (string note in Notes)
        {
            Add(args, "--notes", note);
        }

        Add(args, "--model", HintModel);
        Add(args, "--screen-model", ScreenModel);
        Add(args, "--claude", ClaudePath);
        Add(args, "--claude-wsl", ClaudeWsl);
        return args;
    }

    public bool Equals(WindowArguments? other) =>
        other is not null
        && Name == other.Name
        && Glossary == other.Glossary
        && Screen == other.Screen
        && Session == other.Session
        && Mode == other.Mode
        && Context == other.Context
        && Notes.SequenceEqual(other.Notes)
        && HintModel == other.HintModel
        && ScreenModel == other.ScreenModel
        && ClaudePath == other.ClaudePath
        && ClaudeWsl == other.ClaudeWsl;

    public override int GetHashCode() => HashCode.Combine(Name, Glossary, Screen, Session, Mode, Context, Notes.Count);

    public static string FormatMode(InterviewRole mode) => mode == InterviewRole.Interviewer ? "interviewer" : "candidate";

    private static InterviewRole? ParseMode(string value) => value switch
    {
        "candidate" => InterviewRole.Candidate,
        "interviewer" => InterviewRole.Interviewer,
        _ => null,
    };

    private static void Add(List<string> args, string key, string? value)
    {
        if (value is not null)
        {
            args.AddRange([key, value]);
        }
    }
}

/// <summary>
/// Снимать экран встречи.
/// </summary>
/// <param name="Monitor">Номер монитора с 1, как у <c>meeting start --screen</c>; <see langword="null"/> — основной.</param>
internal sealed record ScreenArgument(int? Monitor);
