using Avalonia;
using Avalonia.Input;
using DungeonMapper.Models;

namespace DungeonMapper.Controls;

/// The pointer shows what a press would do (user, Dec 11): the four-arrow
/// move cursor over anything a press would drag, a hand over things a click
/// opens. Each tool's checks follow OnPointerPressed in the same order, so the
/// cursor never promises a drag that does not happen.
public sealed partial class MapCanvas
{
    private StandardCursorType? _cursorType;
    private Point? _cursorAt; // the last pointer position over the map (screen)

    // what a drag inside the selection would pick up, kept for the hovered cell
    private (CellKey cell, (int, int, int, int)? rect, ToolMode mode, bool movable)? _selectionMovable;

    /// the cursor the map shows now (null: the arrow), for tests
    public StandardCursorType? HoverCursor => _cursorType;

    /// the shift key went down or up while the pointer rests on the map
    /// (shift turns a press into a box)
    public void RefreshCursor(bool shift)
    {
        if (_cursorAt is { } p) UpdateCursor(p, shift);
    }

    private void UpdateCursor(Point screen, bool shift)
    {
        _cursorAt = screen;
        // a drag or resize keeps the cursor it started with
        if (_objResizing || _imgResizing || _labelResizing || _pawnDragging || _dragMoving || _playerFrom is not null) return;
        var want = CursorFor(screen, shift);
        if (want == _cursorType) return;
        _cursorType = want;
        Cursor = want is { } c ? new Cursor(c) : null;
    }

    private StandardCursorType? CursorFor(Point screen, bool shift)
    {
        if (ReadOnlyView && !JoinedTool) return null;
        if (_areaPicked is not null || _formation is not null) return null;
        var world = ScreenToWorld(screen);
        var cell = new CellKey((int)System.Math.Floor(world.X), (int)System.Math.Floor(world.Y));
        const StandardCursorType move = StandardCursorType.SizeAll, hand = StandardCursorType.Hand;

        if (_remote is not null)
        {
            switch (Mode)
            {
                case ToolMode.Pawn:
                    if (shift) return null;
                    if (SelectionMovable(cell)) return move;
                    return _remote.Pawns.TryGetValue(cell, out var placed) && PlayerPawns.Controlled(Library.Find(placed.TemplateId)) ? move : null;
                case ToolMode.Label:
                    if (BoxCursor(screen) is { } lb) return lb;
                    return LabelAt(cell) is { } l && PlayerLabels.Editable(l) ? move : null;
                case ToolMode.Image:
                    if (BoxCursor(screen) is { } ib) return ib;
                    return !shift && Document.ImageAt(cell) is { } im && PlayerImages.Editable(im) ? move : null;
                default:
                    return null;
            }
        }

        switch (Mode)
        {
            case ToolMode.Sight:
                return Document.Pawns.ContainsKey(cell) ? move : null;
            case ToolMode.Select:
                if (!shift && SelectionMovable(cell)) return move;
                if (BoxCursor(screen) is { } sb) return sb;
                if (shift) return null;
                if (Document.Pawns.ContainsKey(cell)) return move;
                if (LabelAt(cell) is not null || Document.ImageAt(cell) is not null || Document.ObjectAt(cell) is not null) return move;
                // what a click opens (SelectClick)
                if (SelectDoorAt(world) is not null || Document.Stairs.ContainsKey(cell)) return hand;
                return PictureRegionAtWorld(world) is not null ? hand : null;
            case ToolMode.Pawn:
                if (shift) return null;
                if (SelectionMovable(cell)) return move;
                return Document.Pawns.ContainsKey(cell) ? move : null;
            case ToolMode.Label:
                if (BoxCursor(screen) is { } lbox) return lbox;
                return LabelAt(cell) is not null ? move : null;
            case ToolMode.Object:
                if (BoxCursor(screen) is { } obox) return obox;
                return !shift && Document.ObjectAt(cell) is not null ? move : null;
            case ToolMode.Image:
                if (BoxCursor(screen) is { } ibox) return ibox;
                return !shift && Document.ImageAt(cell) is not null ? move : null;
            case ToolMode.Door:
                // a click on a door opens it
                return DoorAt(world) is not null ? hand : null;
            case ToolMode.Reveal:
                // the region shape: a click on a region opens it (not while tracing)
                if (Document.Backdrop is null && RevealShape == RevealShape.Region)
                    return !PicturePolygonOpen && PictureRegionAtWorld(world) is not null ? hand : null;
                // a click on an item flips it visible / DM only
                return RevealItemAt(world, cell) is not null ? hand : null;
            default:
                return null;
        }
    }

    /// a press here would pick up the selection's contents (BeginDragMove)
    private bool SelectionMovable(CellKey cell)
    {
        if (_moveArmed || !InSelection(cell) || SelectionRect is not var (x0, y0, x1, y1)) return false;
        var rect = SelectionRect;
        if (_selectionMovable is { } k && k.cell == cell && k.rect == rect && k.mode == Mode) return k.movable;
        bool movable = !SelectionContents(x0, y0, x1, y1).Empty;
        _selectionMovable = (cell, rect, Mode, movable);
        return movable;
    }
}
