using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DungeonMapper.Controls;
using DungeonMapper.Models;
using DungeonMapper.Net;

using static DungeonMapper.Views.Ui;

namespace DungeonMapper.Views;

// multiplayer sessions (see Agent.md "Multiplayer Design", Net/). the DM
// hosts: a timer sends players the PlayerView package of the map picked to
// show, only when it changed. a player joins: this window switches to the
// received map, read only, with the measure tool and the pawn tool for their
// own heroes (sent to the DM, who applies them); their own campaign is left
// alone and comes back on leaving.
public partial class MainWindow
{
    private SessionHost? _host;
    private MapEntry? _shownMap;        // the map players see, picked apart from the open one
    private DispatcherTimer? _publishTimer;
    private SessionClient? _client;
    private SessionBrowser? _browser;
    private DispatcherTimer? _browseTimer;
    private string _joinedMap = "";
    private bool _fitOnNextState;
    // remembered while the app runs
    private string _hostName = "Dungeon Mapper session", _hostCode = "", _playerName = "player",
        _joinCode = "", _joinAddress = "", _joinPort = NetProtocol.DefaultPort.ToString();
    private int _hostPort = NetProtocol.DefaultPort;

    private void InitSession()
    {
        // the last session joined on this machine
        if (!string.IsNullOrWhiteSpace(_settings.JoinName)) _playerName = _settings.JoinName;
        _joinAddress = _settings.JoinAddress;
        _joinCode = _settings.JoinCode;
        if (_settings.JoinPort is > 0 and <= 65535) _joinPort = _settings.JoinPort.ToString();
        MenuHost.Click += (_, _) => { CloseModals(); ShowHostSession(); };
        MenuJoin.Click += (_, _) => { CloseModals(); ShowJoinSession(); };
        MenuLeave.Click += (_, _) => { if (_client is not null) LeavePlayerMode("left the session"); else if (_host is not null) StopHosting(); };
        Closed += (_, _) => { _host?.Dispose(); _client?.Dispose(); _browser?.Dispose(); };
        Canvas.RemoteLabelChanged += SendLabelToHost;
        Canvas.RemoteImageChanged += SendImageToHost;
        Canvas.PlayerMoveRequested += (from, to) =>
        {
            if (_client is not { } cl) { HostPawnRequest(new PawnRequest { Name = SessionHost.HostName, Action = PawnAction.Move, From = from, To = to }); return; }
            _ = System.Threading.Tasks.Task.Run(() => cl.SendPawnMove(from, to));
            SetStatus($"moving {PlayerPawnName(Canvas.RemoteDocument?.Pawns.GetValueOrDefault(from)?.TemplateId)}");
        };
        Canvas.PlayerMoveManyRequested += moves =>
        {
            if (_client is not { } cl) { HostPawnRequest(new PawnRequest { Name = SessionHost.HostName, Action = PawnAction.MoveMany, Moves = moves }); return; }
            _ = System.Threading.Tasks.Task.Run(() => cl.SendPawnMoveMany(moves));
            SetStatus($"moving {Plural(moves.Count, "pawn")}");
        };
        Canvas.PlayerPlaceRequested += (id, at) =>
        {
            if (_client is not { } cl) { HostPawnRequest(new PawnRequest { Name = SessionHost.HostName, Action = PawnAction.Place, TemplateId = id, To = at }); return; }
            _ = System.Threading.Tasks.Task.Run(() => cl.SendPawnPlace(id, at));
            SetStatus($"placing {PlayerPawnName(id)}");
        };
        Canvas.PlayerDeployRequested += pawns =>
        {
            if (_client is not { } cl) { HostPawnRequest(new PawnRequest { Name = SessionHost.HostName, Action = PawnAction.Deploy, Placements = pawns }); return; }
            _ = System.Threading.Tasks.Task.Run(() => cl.SendDeploy(pawns));
        };
    }

    private void RefreshSessionUi()
    {
        bool hosting = _host is not null, joined = _client is not null;
        MenuHost.IsEnabled = !joined;
        MenuJoin.IsEnabled = !hosting && !joined;
        MenuLeave.IsEnabled = hosting || joined;
        MenuLeave.Header = hosting ? "_Stop hosting" : "_Leave session";
        SessionStatus.IsVisible = hosting || joined;
        RefreshHideUi(hosting || joined);
        if (hosting)
        {
            int n = _host!.Players.Count;
            SessionStatus.Text = $"hosting · {Plural(n, "player")} · showing {ShownMap()?.Name ?? "nothing"}";
        }
        else if (joined)
            SessionStatus.Text = $"joined {_client!.SessionName}" + (_joinedMap.Length > 0 ? $" · {_joinedMap}" : " · waiting for the DM");
    }

    // ---------- host ----------

    // the picked map, or the open one when the pick is gone (deleted, another campaign opened)
    private MapEntry? ShownMap() =>
        _shownMap is not null && _project.Maps.Contains(_shownMap) ? _shownMap : _project.Maps.ElementAtOrDefault(_project.ActiveIndex);

    private void ShowHostSession()
    {
        var body = new StackPanel { Spacing = 6, Margin = new(16, 12, 16, 16) };
        var refusal = RefusalLine();
        if (_host is null)
        {
            body.Children.Add(Tx("players on the same network join and see only what you reveal on the map you pick. only you can change or save anything.", "hint"));
            body.Children.Add(FieldLabel("session name"));
            var name = new TextBox { Text = _hostName, Classes = { "field" } };
            body.Children.Add(name);
            body.Children.Add(FieldLabel("session code (optional, players must type it)"));
            var code = new TextBox { Text = _hostCode, Classes = { "field" } };
            body.Children.Add(code);
            body.Children.Add(FieldLabel("port"));
            var port = new TextBox { Text = _hostPort.ToString(), Classes = { "field", "number" }, HorizontalAlignment = HorizontalAlignment.Left };
            body.Children.Add(port);
            AddShownMapChips(body);
            body.Children.Add(refusal);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 8, 0, 0) };
            var go = Btn("start hosting", primary: true);
            var cancel = Btn("cancel");
            go.Click += (_, _) =>
            {
                if (!int.TryParse(port.Text, out int p) || p < 1 || p > 65535) { SetRefusal(refusal, "the port is a number from 1 to 65535"); return; }
                _hostName = string.IsNullOrWhiteSpace(name.Text) ? "Dungeon Mapper session" : name.Text.Trim();
                _hostCode = code.Text?.Trim() ?? "";
                _hostPort = p;
                if (StartHosting() is { } err) { SetRefusal(refusal, err); return; }
                ShowHostSession();
            };
            cancel.Click += (_, _) => { CloseModals(); FocusCanvas(); };
            row.Children.Add(go);
            row.Children.Add(cancel);
            body.Children.Add(row);
        }
        else
        {
            var addrs = NetProtocol.LocalAddresses();
            string where = addrs.Count == 0 ? $"port {_host.Port} (no network address found)" : string.Join("\n", addrs.Select(a => $"{a}:{_host.Port}"));
            body.Children.Add(FieldLabel("players join at"));
            body.Children.Add(new Border { Classes = { "infobox" }, Child = Tx(where + (string.IsNullOrEmpty(_host.Code) ? "" : $"\ncode: {_host.Code}"), "body") });
            body.Children.Add(Tx("players on this network also see the session in their join list.", "hint"));
            AddShownMapChips(body);
            var players = _host.Players;
            body.Children.Add(FieldLabel("players"));
            body.Children.Add(new Border { Classes = { "infobox" }, Child = Tx(players.Count == 0 ? "nobody yet" : string.Join(", ", players), "body") });
            AddHeroPlayers(body, players);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 8, 0, 0) };
            var stop = Btn("stop hosting", danger: true);
            var close = Btn("close");
            stop.Click += (_, _) => { StopHosting(); CloseModals(); FocusCanvas(); };
            close.Click += (_, _) => { CloseModals(); FocusCanvas(); };
            row.Children.Add(stop);
            row.Children.Add(close);
            body.Children.Add(row);
        }
        ShowModal(460, _host is null ? 470 : 440, _host is null ? "Host a session" : "Hosting", _host is null ? null : _host.SessionName,
            new ScrollViewer { Content = body });
        _modalKind = "host";
    }

    // who plays which hero (Player pawn types): players claim theirs when they
    // join; the DM can give any to a joined player or to nobody
    private void AddHeroPlayers(StackPanel body, List<string> players)
    {
        var heroes = ActiveLibrary.Pawns.Where(PlayerPawns.Controlled).OrderBy(t => PawnName(t), StringComparer.CurrentCultureIgnoreCase).ToList();
        if (heroes.Count == 0) return;
        body.Children.Add(FieldLabel("heroes"));
        foreach (var t in heroes)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,160"), Margin = new(0, 1) };
            row.Children.Add(Tx(PawnName(t), "body"));
            var names = new List<string> { "nobody", SessionHost.HostName };
            names.AddRange(players);
            if (t.PlayedBy is { } by && !names.Contains(by, StringComparer.OrdinalIgnoreCase)) names.Add(by);
            var pick = new ComboBox { ItemsSource = names, HorizontalAlignment = HorizontalAlignment.Stretch, Tag = t.Id };
            pick.SelectedItem = t.PlayedBy is { } cur ? names.First(n => string.Equals(n, cur, StringComparison.OrdinalIgnoreCase)) : "nobody";
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedItem is not string n) return;
                SetHeroPlayer(t, n == "nobody" ? null : n);
            };
            Grid.SetColumn(pick, 1);
            row.Children.Add(pick);
            body.Children.Add(row);
        }
    }

    private void AddShownMapChips(StackPanel body)
    {
        body.Children.Add(FieldLabel("map shown to players"));
        var chips = new WrapPanel();
        var shown = ShownMap();
        foreach (var m in _project.Maps)
        {
            var entry = m;
            chips.Children.Add(Chip(m.Name, m == shown, null, () =>
            {
                _shownMap = entry;
                PublishNow();
                RefreshSessionUi();
                ShowHostSession();
            }));
        }
        body.Children.Add(chips);
    }

    /// null when hosting started, else why not
    private string? StartHosting()
    {
        var host = new SessionHost { SessionName = _hostName, Code = _hostCode };
        try { host.Start(_hostPort); }
        catch (SocketException ex) { return $"can not host on port {_hostPort}: {ex.Message}"; }
        _host = host;
        _shownMap ??= _project.Maps.ElementAtOrDefault(_project.ActiveIndex);
        host.PingReceived += (n, x, y) => Dispatcher.UIThread.Post(() => { if (_host == host) OnHostPing(n, x, y); });
        host.LabelRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnLabelRequest(host, r); });
        host.FormationRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnFormationRequest(host, r); });
        host.PawnRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnPawnRequest(host, r); });
        host.AddonActionRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnAddonActionRequest(host, r); });
        host.TemplateRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnTemplateRequest(host, r); });
        host.ImageRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnImageRequest(host, r); });
        host.HeroClaimRequested += r => Dispatcher.UIThread.Post(() => { if (_host == host) OnHeroClaim(host, r); });
        host.PlayersChanged += () => Dispatcher.UIThread.Post(() =>
        {
            RefreshSessionUi();
            if (ModalOverlay.IsVisible && _modalKind == "host") ShowHostSession();
        });
        _publishTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => PublishNow());
        _publishTimer.Start();
        PublishNow();
        RefreshSessionUi();
        SetStatus($"hosting {_hostName} on port {host.Port}", StatusKind.Success);
        return null;
    }

    private void StopHosting()
    {
        _publishTimer?.Stop();
        _host?.Dispose();
        _host = null;
        RefreshSessionUi();
        SetStatus("stopped hosting");
    }

    // sends the shown map's player package. the host skips it when nothing changed
    private void PublishNow()
    {
        if (_host is null) return;
        var shown = ShownMap();
        // sight fog, each player their own view: a package per player, with
        // what their own heroes see and saw. everyone else (and anyone not yet
        // known) gets the shared part: what heroes nobody plays see
        bool own = shown?.Doc.Fog is { Shared: false } && shown.Doc.Backdrop is null;
        var pkg = shown is null
            ? new PlayerPackage()
            : PlayerView.Package(shown.Doc, ActiveLibrary, ActiveObjects, ActivePresets, _project.PluginData,
                own ? UnplayedLit(shown.Doc) : SightFog.Lit(shown.Doc, ActiveLibrary, ActivePresets, _settings));
        Dictionary<string, PlayerPackage>? perPlayer = null;
        if (own && shown is not null)
        {
            perPlayer = new(StringComparer.OrdinalIgnoreCase);
            foreach (var name in _host.Players)
            {
                var lit = SightFog.Lit(shown.Doc, ActiveLibrary, ActivePresets, _settings, name);
                lit.UnionWith(UnplayedLit(shown.Doc));
                perPlayer[name] = PlayerView.Package(shown.Doc, ActiveLibrary, ActiveObjects, ActivePresets, _project.PluginData,
                    lit, shown.Doc.SeenBy.GetValueOrDefault(name));
            }
        }
        if (shown?.Doc.Backdrop is { } b && pkg.Map.Backdrop is { } pb)
        {
            // a picture map: the masked tiles. built off the ui thread; while a
            // build runs the timer waits, the next tick publishes the newest map
            var key = (b.Hash, shown.Doc.PictureReveal.Version, shown.Doc.PictureReveal.Ops.Count, shown.Doc);
            if (_tileResult is { } done && done.key.Equals(key))
            {
                pb.Tiles = done.tiles;
                pb.TileData = done.data;
            }
            else
            {
                if (_tileBuild is not null) return;
                var pic = PicturePool.Get(b.Hash);
                var ops = shown.Doc.PictureReveal.Ops.Select(o => o.Copy()).ToList();
                var builder = _tiles;
                _tileBuild = Task.Run(() => pic is null ? (new List<TileRef>(), new Dictionary<string, byte[]>()) : builder.Build(pic, ops));
                _tileBuild.ContinueWith(t => Dispatcher.UIThread.Post(() =>
                {
                    _tileBuild = null;
                    if (t.IsCompletedSuccessfully) _tileResult = (key, t.Result.tiles, t.Result.data);
                    else
                    {
                        // no tiles until the reveal changes, not a retry every tick
                        _tileResult = (key, new List<TileRef>(), new Dictionary<string, byte[]>());
                        SetStatus($"could not cut the picture for players: {t.Exception?.GetBaseException().Message}", StatusKind.Error);
                    }
                    PublishNow();
                }));
                return;
            }
        }
        if (_host.Publish(shown?.Name ?? "", pkg, perPlayer)) RefreshSessionUi();
    }

    // picture maps: cuts the picture into masked tiles for players (one build at a time)
    private readonly PlayerTiles _tiles = new();
    private Task<(List<TileRef> tiles, Dictionary<string, byte[]> data)>? _tileBuild;
    private ((string, int, int, MapDocument) key, List<TileRef> tiles, Dictionary<string, byte[]> data)? _tileResult;

    // a player moves, places, sets the status of or deploys Player pawns on
    // the map shown to players. checked again here against the real map and
    // library, applied as one undo step of that map and sent back out
    // sight fog: what the heroes nobody plays see (everyone shares it)
    private HashSet<CellKey> UnplayedLit(MapDocument doc) => SightFog.Lit(doc, ActiveLibrary, ActivePresets, _settings, "");

    // a player claims a hero (a Player pawn type nobody else plays) or lets theirs go
    private void OnHeroClaim(SessionHost host, HeroClaimRequest r)
    {
        var t = ActiveLibrary.Find(r.TemplateId);
        if (t is null || !PlayerPawns.Controlled(t)) { host.Notice(r, "that is not a player pawn"); return; }
        if (r.Claim)
        {
            if (SightFog.PlayedBy(t, r.Name)) return;
            if (t.PlayedBy is { } other) { host.Notice(r, $"{other} plays {PawnName(t)}"); return; }
            t.PlayedBy = r.Name;
            SetStatus($"{r.Name} plays {PawnName(t)}", StatusKind.Player);
        }
        else
        {
            if (!SightFog.PlayedBy(t, r.Name)) return;
            t.PlayedBy = null;
            SetStatus($"{r.Name} no longer plays {PawnName(t)}", StatusKind.Player);
        }
        CommitCampaignStep(StatusText.Text ?? "hero claimed");
        if (ModalOverlay.IsVisible && _modalKind == "host") ShowHostSession();
        PublishNow();
    }

    // the DM gives a hero to a player (or to nobody)
    private void SetHeroPlayer(PawnTemplate t, string? player)
    {
        if (string.Equals(t.PlayedBy, player, StringComparison.OrdinalIgnoreCase)) return;
        t.PlayedBy = string.IsNullOrWhiteSpace(player) ? null : player;
        CommitCampaignStep(player is null ? $"nobody plays {PawnName(t)}" : $"{player} plays {PawnName(t)}");
        PublishNow();
    }

    // sight fog: what that player sees, so their requests are judged by it
    // (a pawn out of their sight neither blocks them nor can be moved)
    private PlayerPawns.PlayerSight? SightOf(MapDocument doc, string player)
    {
        if (doc.Fog is not { } fog || doc.Backdrop is not null) return null;
        var lit = fog.Shared ? SightFog.Lit(doc, ActiveLibrary, ActivePresets, _settings) : SightFog.Lit(doc, ActiveLibrary, ActivePresets, _settings, player);
        if (!fog.Shared) lit.UnionWith(UnplayedLit(doc));
        var shown = new HashSet<CellKey>(doc.Revealed);
        shown.UnionWith(lit);
        if (!fog.Shared && doc.SeenBy.TryGetValue(player, out var mine)) shown.UnionWith(mine);
        return new PlayerPawns.PlayerSight(shown, lit);
    }

    // a hero someone else plays: only they move it or set its statuses
    private string? NotYourHero(MapDocument doc, PawnRequest r)
    {
        var lib = ActiveLibrary;
        IEnumerable<string> ids = r.Action switch
        {
            PawnAction.Move => doc.Pawns.TryGetValue(r.From, out var p) ? new[] { p.TemplateId } : Array.Empty<string>(),
            PawnAction.Status => doc.Pawns.TryGetValue(r.To, out var s) ? new[] { s.TemplateId } : Array.Empty<string>(),
            PawnAction.Place => new[] { r.TemplateId },
            PawnAction.MoveMany => r.Moves.Select(m => doc.Pawns.TryGetValue(m.from, out var q) ? q.TemplateId : "").ToArray(),
            _ => r.Placements.Select(x => x.id).ToArray(),
        };
        foreach (var id in ids)
            if (lib.Find(id) is { PlayedBy: { } by } t && !SightFog.PlayedBy(t, r.Name)) return $"{by} plays {PawnName(t)}";
        return null;
    }

    // addons listening for player_move may refuse a player's move (the crawl
    // game: no walking through walls, so far a turn). each gets the route as
    // that player sees the map: built from their copy, so nothing hidden
    // (unseen cells, DM only doors) counts or leaks through a refusal
    private string? AddonsJudgeMoves(MapDocument doc, PawnRequest r, PlayerPawns.PlayerSight? sight)
    {
        if (_pluginManager is not { } pm) return null;
        var listening = _pluginHosts.Where(h => h.Entry.State == PluginSupport.PluginState.On && h.Entry.Instance?.Listens("player_move") == true).ToList();
        if (listening.Count == 0) return null;
        var lib = ActiveLibrary;
        IEnumerable<(CellKey from, CellKey to)> Heroes(IEnumerable<(string id, CellKey to)> places) =>
            places.SelectMany(x => PlayerPawns.HeroCells(doc, lib, new[] { x.id }).Select(c => (c, x.to)));
        var moves = (r.Action switch
        {
            PawnAction.Move => new[] { (r.From, r.To) },
            PawnAction.MoveMany => r.Moves.Select(m => (m.from, m.to)),
            PawnAction.Place => Heroes(new[] { (r.TemplateId, r.To) }),
            PawnAction.Status => Array.Empty<(CellKey, CellKey)>(),
            _ => Heroes(r.Placements.Select(p => (p.id, p.cell))),
        }).Where(m => m.Item1 != m.Item2 && doc.Pawns.ContainsKey(m.Item1)).ToList();
        if (moves.Count == 0) return null;
        var view = PlayerView.Build(doc, sight?.Lit, sight?.Shown);
        var rm = new Route.Map(view, c => view.Revealed.Contains(c) && PlayerPawns.Ground(view, c));
        var routes = moves.Select(m => rm.Find(m.Item1, m.Item2, null, _settings.RoutePathfinderDiagonals)).ToList();
        foreach (var h in listening)
        {
            if (h.Entry.Instance is not { } a) continue;
            var infos = h.PawnsOn(doc).ToDictionary(i => i.Id);
            for (int i = 0; i < moves.Count; i++)
            {
                if (!infos.TryGetValue(doc.Pawns[moves[i].Item1].Id, out var info)) continue;
                string? why = null;
                int k = i;
                if (!pm.Guard(h.Entry, () => why = a.JudgePlayerMove(r.Name, info, moves[k].Item1, moves[k].Item2, routes[k])))
                    return $"the DM's {h.Entry.Name} plugin failed";
                if (why is not null) return $"{h.Entry.Name}: {why}";
            }
        }
        return null;
    }

    private void OnPawnRequest(SessionHost host, PawnRequest r)
    {
        var shown = ShownMap();
        if (shown is null) { host.Notice(r, "the DM is not showing a map"); return; }
        ApplyPawnRequest(shown.Doc, r, why => host.Notice(r, why));
    }

    // a player's pawn request on that map (a joined player's, or the host's
    // while playing): checked like any player's, done, or refused with why
    private void ApplyPawnRequest(MapDocument doc, PawnRequest r, Action<string> refuse)
    {
        var lib = ActiveLibrary;
        var sight = SightOf(doc, r.Name);
        using var seenAs = PlayerPawns.SeenAs(sight);
        bool OnOtherMap(string id) => _project.Maps.Any(m => m.Doc != doc && m.Doc.Pawns.Values.Any(p => p.TemplateId == id));
        string Name(string id) => lib.Find(id) is { } tpl ? PawnName(tpl) : "pawn";
        string? why = r.Action switch
        {
            PawnAction.Move => PlayerPawns.CheckMove(doc, lib, r.From, r.To),
            PawnAction.Place => PlayerPawns.CheckPlace(doc, lib, r.TemplateId, r.To, OnOtherMap(r.TemplateId)),
            PawnAction.Status => PlayerPawns.CheckStatus(doc, lib, ActivePresets, r.To, r.Statuses),
            PawnAction.MoveMany => PlayerPawns.CheckMoveMany(doc, lib, r.Moves),
            _ => PlayerPawns.CheckDeploy(doc, lib, r.Placements, OnOtherMap),
        };
        why ??= NotYourHero(doc, r);
        why ??= AddonsJudgeMoves(doc, r, sight);
        if (why is not null) { refuse(why); return; }
        // pawns players can not see on the landing cells step aside (user,
        // Dec 8): refusing the move would show players where they stand
        var (landings, leaving) = r.Action switch
        {
            PawnAction.Move => (new[] { r.To }, new[] { r.From }),
            PawnAction.Place => (new[] { r.To }, PlayerPawns.HeroCells(doc, lib, new[] { r.TemplateId }).ToArray()),
            PawnAction.MoveMany => (r.Moves.Select(m => m.to).ToArray(), r.Moves.Select(m => m.from).ToArray()),
            PawnAction.Status => (Array.Empty<CellKey>(), Array.Empty<CellKey>()),
            _ => (r.Placements.Select(p => p.cell).ToArray(), PlayerPawns.HeroCells(doc, lib, r.Placements.Select(p => p.id)).ToArray()),
        };
        // nowhere for a hidden pawn to go (a packed map): a plain refusal
        if (PlayerPawns.MakeRoom(doc, landings, leaving) is not { } aside) { refuse("pawns can not go there right now"); return; }
        string done;
        switch (r.Action)
        {
            case PawnAction.Move:
                string moving = Name(doc.Pawns[r.From].TemplateId);
                PlayerPawns.ApplyMove(doc, r.From, r.To);
                done = $"{r.Name} moved {moving} to {r.To.X},{r.To.Y}";
                break;
            case PawnAction.Place:
                bool moved = PlayerPawns.ApplyPlace(doc, lib.Find(r.TemplateId)!, r.To);
                done = $"{r.Name} {(moved ? "moved" : "placed")} {Name(r.TemplateId)} to {r.To.X},{r.To.Y}";
                break;
            case PawnAction.Status:
                var pawn = doc.Pawns[r.To];
                pawn.Statuses = r.Statuses.Select(s => s.Clone()).ToList();
                // a number only on numbered statuses, at least 1 there
                foreach (var e in pawn.Statuses)
                    e.Number = ActivePresets.FindPawnStatus(e.Name).Numbered ? Math.Max(1, e.Number) : 0;
                done = $"{r.Name} set {Name(pawn.TemplateId)} to {StatusNames(pawn)}";
                break;
            case PawnAction.MoveMany:
                PlayerPawns.ApplyMoveMany(doc, r.Moves);
                done = $"{r.Name} moved {Plural(r.Moves.Count, "pawn")}";
                break;
            default:
                var templates = r.Placements.Select(p => lib.Find(p.id)!).Distinct().ToList();
                PlayerPawns.ApplyDeploy(doc, templates, r.Placements);
                done = $"{r.Name} deployed {Plural(r.Placements.Count, "pawn")}";
                break;
        }
        // the DM's status line only: players never hear of it
        if (aside.Count == 1) done += $" · hidden {Name(aside[0].TemplateId)} moved aside to {aside[0].To.X},{aside[0].To.Y}";
        else if (aside.Count > 1) done += $" · {aside.Count} hidden pawns moved aside";
        SetStatus(done, StatusKind.Player);
        CommitStep(StatusText.Text ?? $"{r.Name} changed pawns", doc);
        if (doc == _doc)
        {
            Canvas.Refresh();
            PawnViewsChanged();
            RefreshToolInfo();
        }
        RefreshMaps();
        PublishNow();
    }

    // a player keeps or deletes a formation in the DM's campaign. only
    // formations of Player pawns, new or already only Player pawns
    private void OnFormationRequest(SessionHost host, FormationRequest r)
    {
        var lib = ActiveLibrary;
        string id = r.Formation?.Id ?? r.DeleteId;
        var existing = lib.Formations.Find(f => f.Id == id);
        if (existing is not null && PlayerPawns.CheckFormation(lib, existing) is not null) { host.Notice(r, "only the DM changes that formation"); return; }
        if (r.Formation is { } sent)
        {
            sent.Tidy();
            if (PlayerPawns.CheckFormation(lib, sent) is { } why) { host.Notice(r, why); return; }
            var name = sent.Name.Trim();
            if (name.Length == 0) name = Formation.UniqueName(lib.Formations);
            if (name.Length > 100) name = name[..100];
            if (existing is null)
            {
                lib.Formations.Add(new Formation { Id = sent.Id, Name = name, Members = sent.Members });
                SetStatus($"{r.Name} saved the formation {name}", StatusKind.Player);
            }
            else
            {
                existing.Name = name;
                existing.Members = sent.Members;
                SetStatus($"{r.Name} changed the formation {name}", StatusKind.Player);
            }
        }
        else
        {
            if (existing is null) { host.Notice(r, "that formation is gone"); return; }
            lib.Formations.Remove(existing);
            SetStatus($"{r.Name} deleted the formation {existing.Name}", StatusKind.Player);
        }
        CommitCampaignStep(StatusText.Text ?? $"{r.Name} changed a formation");
        if (Canvas.Mode == ToolMode.Pawn) RefreshPawnPanel();
        PublishNow();
    }

    // a player adds, changes or deletes a label on the map shown to players.
    // one undo step of that map, then sent back out
    private void OnLabelRequest(SessionHost host, LabelRequest r)
    {
        var shown = ShownMap();
        if (shown is null) { host.Notice(r, "the DM is not showing a map"); return; }
        var doc = shown.Doc;
        var before = r.Label is null ? PlayerLabels.Find(doc, r.DeleteId) : PlayerLabels.Find(doc, r.Label.Id);
        string? why = r.Label is null ? PlayerLabels.Delete(doc, r.DeleteId) : PlayerLabels.Set(doc, r.Label, r.Name);
        if (why is not null) { host.Notice(r, why); return; }
        string what = r.Label is null ? $"{r.Name} deleted a label" : before is null ? $"{r.Name} added a label" : $"{r.Name} changed a label";
        CommitStep(what, doc);
        SetStatus(what, StatusKind.Player);
        if (doc == _doc)
        {
            Canvas.Refresh();
            // the DM's open view of that label follows (or closes when it went)
            if (before is not null && Canvas.SelectedLabel == before && _editingLabel != before)
            {
                if (doc.Labels.Contains(before)) ShowLabelConfig(before); else BackToToolView();
            }
        }
        RefreshMaps();
        PublishNow();
    }

    // a player adds, changes or deletes an image on the map shown to players.
    // one undo step of that map, then sent back out
    private void OnImageRequest(SessionHost host, ImageRequest r)
    {
        var shown = ShownMap();
        if (shown is null) { host.Notice(r, "the DM is not showing a map"); return; }
        var doc = shown.Doc;
        var before = PlayerImages.Find(doc, r.Image?.Id ?? r.DeleteId);
        string? why = r.Image is null ? PlayerImages.Delete(doc, r.DeleteId) : PlayerImages.Set(doc, r.Image, r.Name);
        if (why is not null) { host.Notice(r, why); return; }
        string what = r.Image is null ? $"{r.Name} deleted an image" : before is null ? $"{r.Name} placed an image" : $"{r.Name} changed an image";
        CommitStep(what, doc);
        SetStatus(what, StatusKind.Player);
        if (doc == _doc)
        {
            Canvas.Refresh();
            RefreshImagePanel();
            RefreshToolInfo();
        }
        RefreshMaps();
        PublishNow();
    }

    // ---------- join ----------

    private void ShowJoinSession(string? error = null)
    {
        if (_browser is null)
        {
            _browser = new SessionBrowser();
            if (!_browser.Start()) error ??= "can not listen for sessions on this network (port in use?). you can still join by address.";
            _browser.Changed += () => Dispatcher.UIThread.Post(RefreshJoinList);
            _browseTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => RefreshJoinList());
            _browseTimer.Start();
        }
        var body = new StackPanel { Spacing = 6, Margin = new(16, 12, 16, 16) };
        body.Children.Add(Tx("join the DM's session on this network. you see what the DM reveals and can measure, nothing is saved.", "hint"));
        body.Children.Add(FieldLabel("your name"));
        var name = new TextBox { Text = _playerName, Classes = { "field" } };
        name.TextChanged += (_, _) => _playerName = name.Text ?? "";
        body.Children.Add(name);
        body.Children.Add(FieldLabel("session code (if the DM set one)"));
        var code = new TextBox { Text = _joinCode, Classes = { "field" } };
        code.TextChanged += (_, _) => _joinCode = code.Text ?? "";
        body.Children.Add(code);

        body.Children.Add(FieldLabel("sessions on this network"));
        _joinList = new StackPanel { Spacing = 4 };
        body.Children.Add(_joinList);

        body.Children.Add(FieldLabel("or join by address"));
        var addrRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,90"), ColumnSpacing = 6 };
        var addr = new TextBox { Text = _joinAddress, Classes = { "field" }, Watermark = "192.168.1.20" };
        var port = new TextBox { Text = _joinPort, Classes = { "field", "number" } };
        addr.TextChanged += (_, _) => _joinAddress = addr.Text ?? "";
        port.TextChanged += (_, _) => _joinPort = port.Text ?? "";
        Grid.SetColumn(port, 1);
        addrRow.Children.Add(addr);
        addrRow.Children.Add(port);
        body.Children.Add(addrRow);
        _joinRefusal = RefusalLine();
        body.Children.Add(_joinRefusal);
        if (error is not null) SetRefusal(_joinRefusal, error);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 8, 0, 0) };
        var go = Btn("join", primary: true);
        var cancel = Btn("cancel");
        go.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_joinAddress)) { SetRefusal(_joinRefusal, "type the address the DM's app shows, or pick a session above"); return; }
            if (!int.TryParse(_joinPort, out int p) || p < 1 || p > 65535) { SetRefusal(_joinRefusal, "the port is a number from 1 to 65535"); return; }
            Join(_joinAddress.Trim(), p);
        };
        cancel.Click += (_, _) => { CloseModals(); FocusCanvas(); };
        row.Children.Add(go);
        row.Children.Add(cancel);
        body.Children.Add(row);

        ShowModal(460, 560, "Join a session", null, new ScrollViewer { Content = body });
        _modalKind = "join";
        RefreshJoinList();
    }

    private StackPanel? _joinList;
    private TextBlock? _joinRefusal;
    private bool _joining;

    private void RefreshJoinList()
    {
        if (_joinList is null || _browser is null || !ModalOverlay.IsVisible || _modalKind != "join") return;
        _joinList.Children.Clear();
        var found = _browser.Sessions;
        if (found.Count == 0)
        {
            _joinList.Children.Add(Tx("looking... none found yet", "faint"));
            return;
        }
        foreach (var f in found)
        {
            var s = f;
            string extra = (s.NeedsCode ? " · code" : "") + (s.SameVersion ? "" : $" · version {s.HostVersion}, can not join");
            var b = Btn($"{s.Session}  ({s.Address}:{s.Port}){extra}");
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.IsEnabled = s.SameVersion && !_joining;
            b.Click += (_, _) => Join(s.Address, s.Port);
            _joinList.Children.Add(b);
        }
    }

    private void StopBrowsing()
    {
        _browseTimer?.Stop();
        _browser?.Dispose();
        _browser = null;
        _joinList = null;
    }

    /// a join worked: keep what was used for the next time the join window opens
    private void RememberJoin(string address, int port)
    {
        _joinAddress = address;
        _joinPort = port.ToString();
        _settings.JoinName = _playerName.Trim();
        _settings.JoinAddress = address;
        _settings.JoinPort = port;
        _settings.JoinCode = _joinCode.Trim();
        try { _settings.Save(); } catch { /* not saved: still prefilled until the app closes */ }
    }

    private async void Join(string address, int port)
    {
        if (_joining) return;
        _joining = true;
        if (_joinRefusal is not null) SetRefusal(_joinRefusal, null);
        SetStatus($"joining {address}:{port}...");
        try
        {
            var client = await SessionClient.ConnectAsync(address, port, _joinCode.Trim(), string.IsNullOrWhiteSpace(_playerName) ? "player" : _playerName.Trim());
            _joining = false;
            RememberJoin(address, port);
            EnterPlayerMode(client);
        }
        catch (Exception ex)
        {
            _joining = false;
            string why = ex switch
            {
                SessionRefusedException r => $"refused: {r.Message}",
                TimeoutException => "no answer from that address",
                SocketException s => $"could not connect: {s.Message}",
                _ => $"could not join: {ex.Message}",
            };
            SetStatus(why, StatusKind.Error);
            if (_joinRefusal is not null && _modalKind == "join") SetRefusal(_joinRefusal, why);
        }
    }

    // ---------- player mode ----------

    private void EnterPlayerMode(SessionClient client)
    {
        StopBrowsing();
        CloseModals();
        SetPlayerPreview(false);
        _client = client;
        _joinedMap = "";
        _fitOnNextState = true;
        SetTool(ToolMode.Measure);
        Canvas.RemoteDocument = new MapDocument();
        SetEditingUi(false);
        client.StateReceived += (map, pkg) => Dispatcher.UIThread.Post(() => ApplyRemote(client, map, pkg));
        client.PingReceived += (n, x, y) => Dispatcher.UIThread.Post(() => { if (_client == client) OnClientPing(n, x, y); });
        client.NoticeReceived += why => Dispatcher.UIThread.Post(() =>
        {
            if (_client != client) return;
            _pendingLabels.Clear(); // a refused label is not coming back
            _pendingImages.Clear();
            SetStatus($"the DM's map refused: {why}", StatusKind.Error);
        });
        client.Disconnected += reason => Dispatcher.UIThread.Post(() => { if (_client == client) LeavePlayerMode(reason); });
        client.Start();
        RefreshSessionUi();
        SetStatus($"joined {client.SessionName}. you see what the DM reveals. Session > Leave session to go back to your own maps", StatusKind.Success);
    }

    private void ApplyRemote(SessionClient from, string map, PlayerPackage pkg)
    {
        if (_client != from) return;
        _remoteMapName = map;
        var editedBefore = _manageEditId is null ? null : Canvas.Library.Find(_manageEditId);
        KeepPlayerTemplates(pkg.Library);
        Canvas.Library = pkg.Library;
        Canvas.Presets = pkg.Presets;
        Canvas.ObjectTypes = pkg.Objects;
        Canvas.InvalidateImageCache(); // template images are cached by id, the host may have changed one
        KeepOpenLabel(pkg.Map);
        KeepPendingImages(pkg.Map);
        // statuses that wore off between two maps the DM sent show their text
        if (Canvas.RemoteDocument is { } before) Canvas.ShowWoreOff(TurnTracker.Diff(before, pkg.Map, n => pkg.Presets.FindPawnStatus(n).NumberDrops));
        Canvas.RemoteMapName = map; // another map: nothing fades in from the switch
        Canvas.RemoteDocument = pkg.Map;
        _remoteCampaign = pkg.Campaign;
        NotifyPluginsMapChanged();
        // the armed pawn and the panels follow the new library and map
        if (Canvas.ArmedPawn is { } armed)
            Canvas.ArmedPawn = pkg.Library.Find(armed.Id) is { } again && PlayerPawns.Controlled(again) ? again : null;
        if (Canvas.Mode == ToolMode.Pawn)
        {
            if (_playerPawnInfoCell is CellKey c)
            {
                if (pkg.Map.Pawns.TryGetValue(c, out var p) && PlayerPawns.Controlled(pkg.Library.Find(p.TemplateId))) ShowPlayerPawnInfo(p);
                else BackToToolView();
            }
            else if (_formationRenaming is null) RefreshPawnPanel();
        }
        if (Canvas.Mode == ToolMode.Image) RefreshImagePanel();
        RefreshPlayerManage(editedBefore);
        if (map != _joinedMap) _fitOnNextState = true;
        _joinedMap = map;
        if (_fitOnNextState && (pkg.Map.Cells.Count + pkg.Map.FloodRegions.Count > 0 || pkg.Map.Backdrop?.Tiles?.Count > 0)) { Canvas.AutoFit(); _fitOnNextState = false; }
        RefreshSessionUi();
    }

    // labels a player sent that the DM's map has not shown back yet
    private readonly HashSet<string> _pendingLabels = new();

    /// the map label views and commits work on: the DM's open map, or the
    /// received map while joined
    private MapDocument LabelDoc => _client is not null ? Canvas.Document : _doc;

    /// after a label edit: an undo step for the DM, sent to the DM for a player
    private void CommitLabel(MapLabel label)
    {
        if (_client is not null) SendLabelToHost(label);
        else CommitStep(string.IsNullOrWhiteSpace(label.Text) ? "edit label" : $"edit label {label.Text.Split('\n')[0]}");
    }

    private void SendLabelToHost(MapLabel label)
    {
        if (_client is not { } cl || !PlayerLabels.Editable(label)) return;
        _pendingLabels.Add(label.Id);
        var copy = label.CopyAt(label.Cell); // the wire copy is taken off the ui thread
        _ = System.Threading.Tasks.Task.Run(() => cl.SendLabel(copy));
    }

    // a new map from the DM replaces every label object. the label the player
    // has open (view or on map editor) keeps its object, so typing goes on;
    // a label the DM removed or took back closes
    private void KeepOpenLabel(MapDocument incoming)
    {
        foreach (var l in incoming.Labels) _pendingLabels.Remove(l.Id);
        var open = _editingLabel ?? Canvas.SelectedLabel;
        if (open is null || open.Id.Length == 0 || !(Canvas.RemoteDocument?.Labels.Contains(open) ?? false)) return;
        int i = incoming.Labels.FindIndex(l => l.Id == open.Id);
        if (i >= 0 && PlayerLabels.Editable(incoming.Labels[i])) { incoming.Labels[i] = open; return; }
        if (i < 0 && _pendingLabels.Contains(open.Id)) { incoming.Labels.Add(open); return; }
        if (_editingLabel == open) EndLabelEdit(false);
        Canvas.SelectedLabel = null;
        if (Canvas.Mode == ToolMode.Label) BackToToolView();
        SetStatus("the DM took that label back", StatusKind.Warning);
    }

    // images a player sent (null = deleted) that the DM's map has not shown
    // back yet, with when. kept over new maps for a few seconds so a change
    // does not flicker back, then the DM's map wins
    private readonly Dictionary<string, (MapImage? image, DateTime at)> _pendingImages = new();
    private static readonly TimeSpan PendingImageTime = TimeSpan.FromSeconds(3);

    private void SendImageToHost(MapImage im)
    {
        if (_client is not { } cl || !PlayerImages.Editable(im)) return;
        var copy = im.Copy();
        _pendingImages[im.Id] = (copy, DateTime.UtcNow);
        _ = System.Threading.Tasks.Task.Run(() => cl.SendImage(copy));
    }

    private void SendImageDeleteToHost(string id)
    {
        if (_client is not { } cl) return;
        _pendingImages[id] = (null, DateTime.UtcNow);
        _ = System.Threading.Tasks.Task.Run(() => cl.SendImageDelete(id));
    }

    // a new map from the DM: what the player sent and the DM has not shown
    // yet stays as the player left it; what came back as sent is done
    private void KeepPendingImages(MapDocument incoming)
    {
        var now = DateTime.UtcNow;
        foreach (var (id, (sent, at)) in _pendingImages.ToList())
        {
            int i = incoming.Images.FindIndex(x => x.Id == id);
            bool arrived = sent is null ? i < 0 : i >= 0 && SameImage(incoming.Images[i], sent);
            if (arrived || now - at > PendingImageTime) { _pendingImages.Remove(id); continue; }
            if (sent is null) incoming.Images.RemoveAt(i);
            else if (i >= 0) { if (PlayerImages.Editable(incoming.Images[i])) incoming.Images[i] = sent.Copy(); }
            else incoming.Images.Add(sent.Copy());
        }
        // the open image view or handles go when the DM hid or removed it
        if (Canvas.SelectedImageId is { } open && !PlayerImages.Editable(incoming.FindImage(open)))
        {
            Canvas.SelectedImageId = null;
            if (_imageViewId is not null && Canvas.Mode == ToolMode.Image) { _imageViewId = null; BuildImagePanel(); }
        }
    }

    private static bool SameImage(MapImage a, MapImage b) =>
        (a.X, a.Y, a.W, a.H, a.Path, a.Hash, a.Fit, a.KeepShape, a.Turns) == (b.X, b.Y, b.W, b.H, b.Path, b.Hash, b.Fit, b.KeepShape, b.Turns);

    private void LeavePlayerMode(string reason)
    {
        _pendingLabels.Clear();
        _pendingImages.Clear();
        ClearPlayerTemplates();
        if (ModalOverlay.IsVisible && _modalKind == "manage") CloseManage();
        var c = _client;
        _client = null;
        c?.Dispose();
        Canvas.RemoteDocument = null;
        _remoteCampaign = new();
        SyncCampaign();
        Canvas.InvalidateImageCache();
        SetEditingUi(true);
        SetTool(ToolMode.Select);
        Canvas.AutoFit();
        RefreshSessionUi();
        SetStatus($"{reason}. back to your own maps", reason == "left the session" ? StatusKind.Info : StatusKind.Warning);
    }

    // player mode turns off everything that edits or saves
    private void SetEditingUi(bool on)
    {
        foreach (var m in Enum.GetValues<ToolMode>())
            ToolButton(m).IsEnabled = on || m is ToolMode.Measure or ToolMode.Label or ToolMode.Pawn or ToolMode.Image;
        MenuFile.IsEnabled = on;
        MenuEdit.IsEnabled = on;
        MenuManage.IsEnabled = on;
        MenuPlayerPreview.IsEnabled = on;
        MenuHostPlays.IsEnabled = on;
        MapList.IsEnabled = on;
        BtnManageMaps.IsEnabled = on;
    }

    // keys while joined: esc, zoom to fit, measure, move, label, pawn, deploy
    // formation (r rotates it or an armed pawn box) and ping. everything
    // else is swallowed. true when handled here
    /// "poisoned, asleep" or "none", for status bar lines
    private static string StatusNames(Pawn p) =>
        p.Statuses.Count == 0 ? CampaignPresets.NoStatus : string.Join(", ", p.Statuses.Select(s => s.Number > 0 ? $"{s.Name} {s.Number}" : s.Name));

    private bool PlayerKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) return false;
        if (e.Key == Key.R && (Canvas.FormationArmed || Canvas.MoveArmed) && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift) return false;
        if (e.KeyModifiers != KeyModifiers.None) return true;
        foreach (var name in new[] { AppSettings.FitHotkey, nameof(ToolMode.Measure), nameof(ToolMode.Label), nameof(ToolMode.Pawn), nameof(ToolMode.Image), AppSettings.FormationHotkey, AppSettings.PingHotkey })
            if (Enum.TryParse<Key>(_settings.ToolHotkeys.GetValueOrDefault(name, ""), out var k) && k == e.Key) return false;
        return true;
    }
}

// the players' pawns while joined: a placed pawn's view
// (the pawn tool panel is the DM's, cut down: MainWindow.Pawns.cs)
public partial class MainWindow
{
    // the cell of the placed pawn whose view is open, null when none
    private CellKey? _playerPawnInfoCell;

    private string PlayerPawnName(string? id) => Canvas.Library.Find(id ?? "") is { } t ? PawnName(t) : "pawn";

    // a placed Player pawn: header, status chips (sent to the DM), count
    private void ShowPlayerPawnInfo(Pawn pawn)
    {
        var cell = pawn.Cell;
        var t = PanelLibrary.Find(pawn.TemplateId);
        ToolPanel.ClearItem($"pawn at {cell.X},{cell.Y}");
        Canvas.HighlightCell = cell;
        Canvas.HighlightPawn = true;
        Canvas.Refresh();
        _playerPawnInfoCell = cell;
        if (t is null) { ToolPanel.AddHint("this pawn's template is missing"); return; }
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("40,*"), ColumnSpacing = 8, Margin = new Avalonia.Thickness(0, 0, 0, 4) };
        head.Children.Add(PawnIcon(t, 40, statuses: pawn.Statuses));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        titles.Children.Add(new TextBlock { Text = PawnName(t), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Hx("#e6e6ee"), TextTrimming = TextTrimming.CharacterEllipsis });
        var aff = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var affName = PawnTemplate.NormalizeAffiliation(t.Affiliation);
        if (PanelPresets.AffiliationColors.FirstOrDefault(a => a.Name == affName) is { } ac) aff.Children.Add(AffDot(ac, 10));
        aff.Children.Add(Txt(affName, 12, "#9a9aaa"));
        if (t.Hero) aff.Children.Add(Txt("hero", 10, "#9ab8ff"));
        titles.Children.Add(aff);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        ToolPanel.AddButtonRaw(head);

        AddStatusList(pawn); // sent to the DM (MainWindow.PawnStatuses.cs)
        ToolPanel.AddInfo($"{PanelDoc.Pawns.Values.Count(p => p.TemplateId == pawn.TemplateId)} on this map");
        AddAddonPawnSections(pawn); // addons' sections (MainWindow.AddonUi.cs)
        ToolPanel.AddButton("back to pawns", BackToToolView);
    }
}
