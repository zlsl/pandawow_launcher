using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class QuestDetailsViewModel(
    int questId,
    string initialTitle,
    WowheadQuestClient client,
    NewsImageService imageService,
    Func<WowheadRelatedQuest, Task> openRelatedQuest) : ViewModelBase
{
    private string _title = initialTitle;
    private string _text = string.Empty;
    private string _sourceText = $"Wowhead · quest={questId}";
    private bool _isLoading = true;
    private string _statusText = "Загрузка данных Wowhead…";
    private WowheadQuestMapViewModel? _map;

    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public string Text { get => _text; private set => SetProperty(ref _text, value); }
    public string SourceText
    {
        get => _sourceText;
        private set => SetProperty(ref _sourceText, value);
    }
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }
    public WowheadQuestMapViewModel? Map
    {
        get => _map;
        private set
        {
            if (SetProperty(ref _map, value)) OnPropertyChanged(nameof(HasMap));
        }
    }
    public bool HasMap => Map is not null;
    public ObservableCollection<QuestImageViewModel> Images { get; } = [];
    public ObservableCollection<WowheadQuestComment> Comments { get; } = [];
    public ObservableCollection<RelatedQuestViewModel> RelatedQuests { get; } = [];

    public async Task LoadAsync()
    {
        var article = await client.GetAsync(questId);
        Title = article.Title;
        Text = article.Text;
        SourceText = $"Wowhead · quest={article.QuestId}";
        Map = article.Map is null ? null : new WowheadQuestMapViewModel(article.Map);
        foreach (var comment in article.Comments) Comments.Add(comment);
        foreach (var quest in article.RelatedQuests)
        {
            RelatedQuests.Add(new RelatedQuestViewModel(
                quest,
                new AsyncRelayCommand(() => openRelatedQuest(quest))));
        }
        IsLoading = false;
        StatusText = string.Empty;

        foreach (var uri in article.ImageUris)
        {
            var bitmap = await imageService.LoadAsync(uri.AbsoluteUri);
            if (bitmap is not null)
            {
                Images.Add(new QuestImageViewModel(bitmap, uri.AbsoluteUri));
            }
        }

        if (Map is not null && Map.ZoneId > 0)
        {
            var mapUri = new Uri(
                $"https://wow.zamimg.com/images/wow/mists/maps/ruru/normal/"
                + $"{Map.ZoneId}.jpg");
            Map.Image = await imageService.LoadAsync(mapUri.AbsoluteUri);
        }
    }
}

public sealed record QuestImageViewModel(Bitmap Image, string Source);

public sealed class WowheadQuestMapViewModel : ViewModelBase
{
    private Bitmap? _image;

    public WowheadQuestMapViewModel(WowheadQuestMap map)
    {
        ZoneId = map.ZoneId;
        Zone = map.Zone;

        var duplicateIndexes = new Dictionary<(double X, double Y), int>();
        var duplicateCounts = map.Points
            .GroupBy(point => (Math.Round(point.X, 2), Math.Round(point.Y, 2)))
            .ToDictionary(group => group.Key, group => group.Count());

        Points = map.Points.Select((point, index) =>
        {
            var key = (Math.Round(point.X, 2), Math.Round(point.Y, 2));
            duplicateIndexes.TryGetValue(key, out var duplicateIndex);
            duplicateIndexes[key] = duplicateIndex + 1;
            return new WowheadQuestMapPointViewModel(
                point,
                index + 1,
                duplicateIndex,
                duplicateCounts[key]);
        }).ToArray();
    }

    public int ZoneId { get; }
    public string Zone { get; }
    public IReadOnlyList<WowheadQuestMapPointViewModel> Points { get; }
    public Bitmap? Image
    {
        get => _image;
        set => SetProperty(ref _image, value);
    }
}

public sealed class WowheadQuestMapPointViewModel(
    WowheadQuestMapPoint point,
    int number,
    int duplicateIndex,
    int duplicateCount)
{
    private const double MapWidth = 520;
    private const double MapHeight = 360;
    private const double MarkerSize = 24;

    public string Name { get; } = point.Name;
    public string NumberText { get; } = number.ToString();
    public string Kind => point.Kind switch
    {
        "start" => "Начало",
        "end" => "Завершение",
        _ => "Цель"
    };
    public string Coordinates => $"{point.X:0.0}, {point.Y:0.0}";
    public double Left => Math.Clamp(
        Math.Clamp(point.X, 0, 100) / 100 * MapWidth
        - MarkerSize / 2
        + DuplicateOffsetX,
        0,
        MapWidth - MarkerSize);
    public double Top => Math.Clamp(
        Math.Clamp(point.Y, 0, 100) / 100 * MapHeight
        - MarkerSize / 2
        + DuplicateOffsetY,
        0,
        MapHeight - MarkerSize);
    public string Color => point.Kind switch
    {
        "start" => "#4CC97A",
        "end" => "#62A8FF",
        _ => "#F2A93B"
    };

    private double DuplicateOffsetX => duplicateCount <= 1
        ? 0
        : Math.Cos(2 * Math.PI * duplicateIndex / duplicateCount) * 14;

    private double DuplicateOffsetY => duplicateCount <= 1
        ? 0
        : Math.Sin(2 * Math.PI * duplicateIndex / duplicateCount) * 14;
}

public sealed record RelatedQuestViewModel(
    WowheadRelatedQuest Quest,
    System.Windows.Input.ICommand OpenCommand)
{
    public string Name => Quest.Name;
    public string IdText => $"quest={Quest.Id}";
}
