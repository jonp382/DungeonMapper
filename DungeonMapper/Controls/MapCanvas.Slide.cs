using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

// pawns slide to their new cell instead of jumping (user, Dec 5). written
// before pawns had ids (Pawn.Id, Dec 11; matching by id would now be
// possible), so moves are found when drawing: a pawn type that left one cell and turned up at another since the
// last frame moved there, the nearest pairs first when several of a type
// moved at once. that covers drags, formation moves, undo and redo, and the
// players' view in a session alike. a map switch (other floor and walls)
// starts fresh instead of sliding pawns across from the old map.
public partial class MapCanvas
{
    public const double SlideMinMs = 180, SlidePerCellMs = 45, SlideMaxMs = 450;

    private Dictionary<CellKey, string>? _slideLast;          // last frame's pawns: cell -> type
    private (int cells, int walls)? _slideMapSig;               // last frame's map, to spot a switch
    private MapDocument? _slideDoc;
    private readonly Dictionary<CellKey, (Point from, DateTime start, double ms)> _slides = new();
    private DispatcherTimer? _slideTimer;

    /// a pawn on its way to this cell (tests)
    public bool IsSliding(CellKey c) => _slides.ContainsKey(c);

    /// jumps every slide to its end (tests: timers do not tick headless)
    public void FinishSlides()
    {
        _slides.Clear();
        _slideTimer?.Stop();
        InvalidateVisual();
    }

    /// where a pawn is drawn now, in world cells (its top left corner)
    private Point PawnDrawCell(CellKey c, DateTime now)
    {
        if (!_slides.TryGetValue(c, out var s)) return new Point(c.X, c.Y);
        double t = Math.Clamp((now - s.start).TotalMilliseconds / s.ms, 0, 1);
        double e = 1 - Math.Pow(1 - t, 3); // ease out: quick off the mark, settles gently
        return new Point(s.from.X + (c.X - s.from.X) * e, s.from.Y + (c.Y - s.from.Y) * e);
    }

    /// the screen shift to draw a pawn at (zero when it is not sliding)
    private Vector PawnShift(CellKey c, DateTime now)
    {
        if (!_slides.ContainsKey(c)) return default;
        var at = PawnDrawCell(c, now);
        return new Vector((at.X - c.X) * _scale, (at.Y - c.Y) * _scale);
    }

    /// compares the pawns with the last frame and starts a slide for each
    /// move. called once a frame, before the pawns are drawn
    private void UpdateSlides(DateTime now)
    {
        var sig = (Document.Cells.Count, Document.Walls.Count);
        var current = new Dictionary<CellKey, string>(Document.Pawns.Count);
        foreach (var (c, p) in Document.Pawns) current[c] = p.TemplateId;
        // a different map: no slides across. a remote session swaps in a new
        // document every update, so only a changed floor and walls count
        bool newMap = _slideLast is null || (!ReferenceEquals(_slideDoc, Document) && _slideMapSig != sig);
        var last = _slideLast;
        _slideLast = current;
        _slideDoc = Document;
        _slideMapSig = sig;
        if (newMap) { _slides.Clear(); return; }

        // ended slides go
        foreach (var k in _slides.Where(kv => (now - kv.Value.start).TotalMilliseconds >= kv.Value.ms).Select(kv => kv.Key).ToList())
            _slides.Remove(k);
        // a slide whose pawn has gone from its cell goes too
        foreach (var k in _slides.Keys.Where(k => !current.ContainsKey(k)).ToList())
            _slides.Remove(k);

        var left = last!.Where(kv => !current.TryGetValue(kv.Key, out var t) || t != kv.Value).ToList();
        var arrived = current.Where(kv => !last!.TryGetValue(kv.Key, out var t) || t != kv.Value).ToList();
        if (left.Count == 0 || arrived.Count == 0) return;

        // where each departed pawn was drawn (mid slide, if it was sliding)
        var froms = left.Select(kv => (cell: kv.Key, type: kv.Value, at: PawnDrawCell(kv.Key, now))).ToList();
        var pairs = new List<(double d, int from, CellKey to)>();
        for (int i = 0; i < froms.Count; i++)
            foreach (var (to, type) in arrived)
                if (froms[i].type == type)
                    pairs.Add((Math.Sqrt(Math.Pow(froms[i].at.X - to.X, 2) + Math.Pow(froms[i].at.Y - to.Y, 2)), i, to));
        var usedFrom = new HashSet<int>();
        var usedTo = new HashSet<CellKey>();
        foreach (var (d, i, to) in pairs.OrderBy(p => p.d))
        {
            if (usedFrom.Contains(i) || usedTo.Contains(to)) continue;
            usedFrom.Add(i); usedTo.Add(to);
            if (d < 0.01) continue;
            double ms = Math.Clamp(SlideMinMs + SlidePerCellMs * d, SlideMinMs, SlideMaxMs);
            _slides[to] = (froms[i].at, now, ms);
        }
        if (_slides.Count > 0)
        {
            if (_slideTimer is null)
            {
                _slideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                _slideTimer.Tick += (_, _) =>
                {
                    if (_slides.Count == 0) { _slideTimer!.Stop(); return; }
                    InvalidateVisual();
                };
            }
            _slideTimer.Start();
        }
    }
}
