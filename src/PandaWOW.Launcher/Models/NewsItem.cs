using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Media.Imaging;

namespace PandaWOW.Launcher.Models;

public sealed class NewsItem : INotifyPropertyChanged
{
    private Bitmap? _image;
    private string _articleText = string.Empty;
    private string _articleStatus = string.Empty;
    private bool _isArticleLoading;

    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required string PublishedAt { get; init; }
    public required string AccentColor { get; init; }
    public required string ImageUrl { get; init; }
    public bool IsCalendarEvent { get; init; }
    public string CalendarStatus { get; init; } = string.Empty;
    public Uri? ArticleUri { get; init; }
    public required ICommand ViewCommand { get; init; }
    public required ICommand OpenExternalCommand { get; init; }

    public Bitmap? Image
    {
        get => _image;
        set
        {
            if (ReferenceEquals(_image, value))
            {
                return;
            }

            _image = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasImage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowCalendarFallback)));
        }
    }

    public string ArticleText
    {
        get => _articleText;
        set
        {
            if (_articleText == value)
            {
                return;
            }

            _articleText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ArticleText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasArticleText)));
        }
    }

    public string ArticleStatus
    {
        get => _articleStatus;
        set
        {
            if (_articleStatus == value)
            {
                return;
            }

            _articleStatus = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ArticleStatus)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasArticleStatus)));
        }
    }

    public bool IsArticleLoading
    {
        get => _isArticleLoading;
        set
        {
            if (_isArticleLoading == value)
            {
                return;
            }

            _isArticleLoading = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsArticleLoading)));
        }
    }

    public bool HasArticleText => !string.IsNullOrWhiteSpace(ArticleText);
    public bool HasArticleStatus => !string.IsNullOrWhiteSpace(ArticleStatus);
    public bool HasImage => Image is not null;
    public bool HasCalendarStatus => !string.IsNullOrWhiteSpace(CalendarStatus);
    public bool ShowCalendarFallback => IsCalendarEvent && Image is null;

    public event PropertyChangedEventHandler? PropertyChanged;
}
