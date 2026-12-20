using System;
using System.Linq;
using DungeonMapper.Controls;
using DungeonMapper.Models;
using DungeonMapper.Net;

namespace DungeonMapper.Views;

// host modes (Agent.md "Host modes"): the host is the DM (sees everything),
// or plays: the map shows only what the host's own heroes see, as a joined
// player's would, and the host moves them under the same rules as a player
// (their moves are requests, judged like a player's, addons too). the host
// plays as SessionHost.HostName, alone or with players joined. only the map
// is hidden: panels and menus stay the DM's. the View menu or an addon
// (dm.set_host_plays) switches it
public partial class MainWindow
{
    private bool HostPlays => Canvas.PlayView is not null;

    // the tools the host plays with; any other one is the DM's again
    private static bool PlayTool(ToolMode m) => m is ToolMode.Pawn or ToolMode.Measure;

    private void SetHostPlays(bool on)
    {
        if (on == HostPlays) { MenuHostPlays.IsChecked = on; return; }
        if (on && Joined) { MenuHostPlays.IsChecked = false; return; }
        if (on)
        {
            SetPlayerPreview(false);
            Canvas.CancelMove(); Canvas.CancelFormation(); Canvas.CancelAreaPick(); Canvas.CancelLine();
            if (!PlayTool(Canvas.Mode)) SetTool(ToolMode.Pawn);
            Canvas.PlayView = HostView;
        }
        else Canvas.PlayView = null;
        MenuHostPlays.IsChecked = on;
        bool any = ActiveLibrary.Pawns.Any(t => SightFog.PlayedBy(t, SessionHost.HostName));
        SetStatus(!on ? "you are the DM again: you see everything"
            : any ? "you play your heroes: you see what they see and move them as a player. esc or another tool: the DM again"
            : "you play, but no hero is yours: tick \"your hero\" in the crawl panel, or pick \"host\" in the hosting window's heroes",
            on && !any ? StatusKind.Warning : StatusKind.Info);
        RefreshToolInfo();
        NotifyPluginsMapChanged(); // addons that act for the host's heroes follow
        FocusCanvas();
    }

    // what the host as a player would be sent: their heroes' sight (or the
    // shared one), the revealed map, nothing DM only
    private MapDocument HostView(MapDocument doc)
    {
        var sight = SightOf(doc, SessionHost.HostName);
        return PlayerView.Build(doc, sight?.Lit, sight?.Shown);
    }

    // the host's pawn request while playing: judged and done like a joined
    // player's, on the open map; a refusal goes to the status line
    private void HostPawnRequest(PawnRequest r)
    {
        if (!HostPlays) return;
        ApplyPawnRequest(_doc, r, why => SetStatus(why, StatusKind.Error));
    }

    // a pawn the host clicked in the play view: the real one (the view is a copy)
    private Pawn? RealPawn(Pawn p) =>
        HostPlays ? _doc.Pawns.Values.FirstOrDefault(q => q.Id == p.Id) : p;
}
