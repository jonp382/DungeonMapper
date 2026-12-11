namespace DungeonMapper.Views;

// hide ui (user, Dec 8; instead of the TV window idea): while hosting or
// joined, a status bar button hides everything but the status bar (menu,
// toolbar, map strip, side panel, combat tracker) so a screen shows just the
// map. the same button brings it back; leaving the session does too.
// hotkeys keep working while hidden.
public partial class MainWindow
{
    private bool _uiHidden;

    private void InitHideUi()
    {
        BtnHideUi.Click += (_, _) => { SetUiHidden(!_uiHidden); FocusCanvas(); };
        SetUiHidden(false); // its tooltip
    }

    private void SetUiHidden(bool hidden)
    {
        _uiHidden = hidden;
        TopChrome.IsVisible = MapStrip.IsVisible = ToolPanel.IsVisible = CombatTrackerHost.IsVisible = AddonPanelsHost.IsVisible = !hidden;
        BtnHideUi.Content = hidden ? "show ui" : "hide ui";
        Avalonia.Controls.ToolTip.SetTip(BtnHideUi, hidden
            ? "bring back the menu, toolbar, map list and side panel"
            : "hide everything but this bar, so the screen shows just the map. hotkeys still work");
    }

    /// the button shows only in a session; leaving one brings the ui back
    private void RefreshHideUi(bool inSession)
    {
        BtnHideUi.IsVisible = inSession;
        if (!inSession && _uiHidden) SetUiHidden(false);
    }
}
