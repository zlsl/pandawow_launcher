using Avalonia.Controls;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class QuestDetailsService(
    WowheadQuestClient wowheadClient,
    IPlatformService platformService,
    NewsImageService imageService)
{
    public Task ShowAsync(
        Window owner,
        int questId,
        string title) =>
        ShowCoreAsync(owner, questId, title);

    public async Task ShowAsync(
        Window owner,
        Bridge.BridgeQuestRecord quest)
    {
        if (quest.QuestId is not > 0)
        {
            platformService.OpenUrl(WowheadQuestClient.GetSearchUri(quest.DisplayTitle));
            return;
        }
        await ShowCoreAsync(owner, quest.QuestId.Value, quest.DisplayTitle);
    }

    private async Task ShowCoreAsync(
        Window owner,
        int questId,
        string title)
    {
        var uri = WowheadQuestClient.GetQuestUri(questId);
        var viewModel = new QuestDetailsViewModel(
            questId,
            title,
            wowheadClient,
            imageService,
            async related => await ShowCoreAsync(
                owner,
                related.Id,
                related.Name));
        var window = new QuestDetailsWindow { DataContext = viewModel };
        window.Show(owner);
        try
        {
            await viewModel.LoadAsync();
        }
        catch (Exception error) when (
            error is HttpRequestException
            or IOException
            or InvalidDataException
            or TaskCanceledException)
        {
            window.Close();
            LauncherLog.Warning(
                "Quest",
                $"Could not load Wowhead quest {questId}: {error.Message}. "
                + "Opening browser.");
            platformService.OpenUrl(uri);
        }
    }
}
