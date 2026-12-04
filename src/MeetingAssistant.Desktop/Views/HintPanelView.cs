using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MeetingAssistant.Application.Meetings.Interview;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Панель быстрых подсказок собеседования в окне хода записи: блоки в порядке прихода, ответ растёт по мере прихода.
/// Блоки открывает и дописывает сценарий подсказок из своих потоков, поэтому всё идёт постами в поток окна: посты
/// исполняются по порядку, и текст блока приходит после самого блока.
/// </summary>
internal sealed class HintPanelView : UserControl, IHintPanel
{
    private readonly StackPanel _blocks = new() { Spacing = 10 };
    private readonly TextBlock _empty = Ui.Caption("Подсказок пока нет");

    public HintPanelView(string title)
    {
        var scroll = new ScrollViewer { Content = _blocks };
        EndFollower.Attach(scroll);
        _blocks.Children.Add(_empty);

        var head = Ui.CardTitle(title);
        head.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(head, Dock.Top);
        Content = Ui.CardFrame(new DockPanel
        {
            LastChildFill = true,
            Children =
            {
                head,
                new Border
                {
                    Background = Ui.Inset,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 10),
                    MinHeight = 80,
                    Child = scroll,
                },
            },
        });
    }

    public IHintBlock Open(string header)
    {
        var block = new Block();
        Dispatcher.UIThread.Post(() =>
        {
            _empty.IsVisible = false;
            _blocks.Children.Add(new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock
                    {
                        Text = header,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Ui.Muted,
                        FontSize = 12,
                        FontWeight = FontWeight.SemiBold,
                    },
                    block.Body,
                },
            });
        });
        return block;
    }

    /// <summary>
    /// Блок открывают из любого потока, а элементы окна создаются только в его потоке: текст блока появляется
    /// постом <see cref="Open"/>, раньше постов <see cref="Append"/>.
    /// </summary>
    private sealed class Block : IHintBlock
    {
        private SelectableTextBlock? _body;

        public SelectableTextBlock Body => _body ??= new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Text,
            FontSize = 13,
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        public void Append(string text) => Dispatcher.UIThread.Post(() =>
        {
            Body.Text += text;
            Body.IsVisible = true;
        });
    }
}
