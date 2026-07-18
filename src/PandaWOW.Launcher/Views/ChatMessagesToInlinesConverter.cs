using System.Globalization;
using Avalonia.Controls.Documents;
using Avalonia.Data.Converters;
using Avalonia.Media;
using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Views;

public sealed class ChatMessagesToInlinesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var inlines = new InlineCollection();
        if (value is not IEnumerable<BridgeChatMessageRecord> messages)
        {
            return inlines;
        }

        var first = true;
        foreach (var message in messages)
        {
            if (!first)
            {
                inlines.Add(new Run(Environment.NewLine));
            }

            foreach (var segment in message.Segments)
            {
                inlines.Add(new Run(segment.Text)
                {
                    Foreground = Brush.Parse(segment.Color),
                    FontWeight = segment.IsBold ? FontWeight.Bold : FontWeight.Normal
                });
            }

            first = false;
        }

        return inlines;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
