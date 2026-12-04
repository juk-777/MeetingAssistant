using System.Globalization;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Аргументы окна: заполняют форму, но запись не запускают.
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

    public const string Usage = "meeting-window [--name <имя>] [--glossary <файл>] [--screen [<монитор>]] [--session <метка>]";

    public static Result<WindowArguments> Parse(IReadOnlyList<string> args)
    {
        string? name = null;
        string? glossary = null;
        ScreenArgument? screen = null;
        string? session = null;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--name" when i + 1 < args.Count:
                    name = args[++i];
                    break;
                case "--glossary" when i + 1 < args.Count:
                    glossary = args[++i];
                    break;
                case "--screen":
                    int? monitor = null;

                    if (i + 1 < args.Count && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                    {
                        monitor = number;
                        i++;
                    }

                    screen = new ScreenArgument(monitor);
                    break;
                case "--session" when i + 1 < args.Count:
                    session = args[++i];
                    break;
                default:
                    return Result.Failure<WindowArguments>(new Error(InvalidCode, $"Аргумент «{args[i]}» не знаю. {Usage}"));
            }
        }

        return Result.Success(new WindowArguments(name, glossary, screen, session));
    }

    /// <summary>
    /// Аргументы командной строки, которые <see cref="Parse"/> разберёт в те же значения.
    /// </summary>
    public IReadOnlyList<string> Format()
    {
        List<string> args = [];

        if (Name is not null)
        {
            args.AddRange(["--name", Name]);
        }

        if (Glossary is not null)
        {
            args.AddRange(["--glossary", Glossary]);
        }

        if (Screen is not null)
        {
            args.Add("--screen");

            if (Screen.Monitor is { } monitor)
            {
                args.Add(monitor.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (Session is not null)
        {
            args.AddRange(["--session", Session]);
        }

        return args;
    }
}

/// <summary>
/// Снимать экран встречи.
/// </summary>
/// <param name="Monitor">Номер монитора с 1, как у <c>meeting start --screen</c>; <see langword="null"/> — основной.</param>
internal sealed record ScreenArgument(int? Monitor);
