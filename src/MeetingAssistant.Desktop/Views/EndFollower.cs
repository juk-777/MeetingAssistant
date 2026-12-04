using Avalonia.Controls;
using Avalonia.Threading;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Прокрутка у конца остаётся у конца: человек смотрит на последнее - и когда текста прибавилось, и когда область
/// ужалась (итог после остановки, окно ниже). Прокрутку, отведённую человеком вверх, это не сбрасывает.
/// </summary>
internal static class EndFollower
{
    public static void Attach(ScrollViewer viewer)
    {
        bool followEnd = true;

        viewer.ScrollChanged += (_, e) =>
        {
            bool resized = e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0;

            if (resized && followEnd)
            {
                Dispatcher.UIThread.Post(viewer.ScrollToEnd, DispatcherPriority.Loaded);
                return;
            }

            followEnd = viewer.Offset.Y >= viewer.Extent.Height - viewer.Viewport.Height - 1;
        };
    }
}
