using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace DungeonMapper.PluginSupport;

// the schema UI (agent/plugins.md, step 3): an addon describes what it wants
// with these, the window draws them in the app's own styles. nothing here is
// Avalonia or Lua: LuaAddon builds them from Lua tables, the window renders
// them. a callback throws (AddonException) when the addon fails; the window
// runs callbacks through PluginManager.Guard

/// one piece of an addon's panel or pawn menu section. Kind is one of
/// UiNode.Kinds; each kind reads only the fields it needs
public sealed class UiNode
{
    public static readonly string[] Kinds = ["text", "section", "button", "row", "toggle", "number", "textbox", "choice", "list", "divider", "portrait", "column", "tag", "grid", "icon", "color"];

    public string Kind { get; init; } = "text";
    /// text, section title, list item text
    public string? Text { get; init; }
    /// a list item's second line, a section's description
    public string? Sub { get; init; }
    /// text: body, muted, strong, label, refusal. button: primary, danger, quiet
    public string? Style { get; init; }
    /// a tag's or a text's color, "#rrggbb"
    public string? Color { get; init; }
    public string? Tip { get; init; }
    /// a button's or a field's label
    public string? Label { get; init; }
    public string? Placeholder { get; init; }
    /// a list item or portrait for a pawn: its icon, and a click finds it on the map
    public string? PawnId { get; init; }
    public bool Enabled { get; init; } = true;
    /// a list item: the current one (highlighted)
    public bool Active { get; init; }
    /// a list item: greyed (done, out of play)
    public bool Dim { get; init; }
    public bool BoolValue { get; init; }
    public double NumberValue { get; init; }
    public double Min { get; init; } = -999999;
    public double Max { get; init; } = 999999;
    /// a number box where "-7" or "+5" changes the value by that much
    /// (hp: damage and healing), kept within min and max
    public bool Relative { get; init; }
    /// a textbox's suggestions, shown as the user types (an item catalog)
    public List<string> Suggestions { get; init; } = new();
    public string? StringValue { get; init; }
    public List<string> Options { get; init; } = new();
    /// a choice's options shown greyed out, not pickable
    public List<string> Disabled { get; init; } = new();
    /// a color piece: a "none" button that clears it (on_change(""))
    public bool Clearable { get; init; }
    /// row: its pieces. list: its items (kind "item")
    public List<UiNode> Items { get; init; } = new();
    /// a column's width (null = as wide as its pieces)
    public double? Width { get; init; }
    /// a grid's columns (a calendar: 7)
    public int Columns { get; init; } = 7;
    /// a name an addon gives a piece: a button floating text rises from
    /// (panel.float), a collapsible section's remembered state
    public string? Key { get; init; }
    /// a section that folds (its pieces up to the next section), and whether
    /// it starts folded
    public bool Collapsible { get; init; }
    public bool Collapsed { get; init; }
    /// an icon (AddonIcons.Names): the icon piece's, a grid cell's corner
    public string? Icon { get; init; }
    /// a grid cell's background tint, "#rrggbb"
    public string? Fill { get; init; }
    /// a grid cell's border color (a search match)
    public string? Outline { get; init; }
    /// a list item's second line made of pieces (icons with numbers), instead of Sub
    public List<UiNode> Parts { get; init; } = new();
    /// a list item's controls at its right
    public List<UiNode> Right { get; init; } = new();
    /// a list item's empty text
    public string? Empty { get; init; }
    /// a grid cell's look (its `style`), or a grid's look for all its cells
    /// (`cell_style`, under each cell's own)
    public CellStyle? CellStyle { get; init; }
    /// a grid cell that is a checkbox: ticked or not (its click is on_click)
    public bool? Check { get; init; }
    /// a grid's column widths in pixels (the rest share what is left); a
    /// grid with widths keeps to them instead of filling the panel
    public List<double>? Widths { get; init; }
    /// a grid's cell height in pixels (cell_height), or null for the usual 40
    /// at least (small squares: spell slots)
    public double? CellHeight { get; init; }
    /// a grid's least cell width (cell_width): as many columns as fit the
    /// width, more when the panel is widened, fewer when narrowed; null: Columns
    public double? CellWidth { get; init; }
    /// a grid whose cells drag to reorder: (from, to), 1-based
    public Action<int, int>? OnMove { get; init; }
    public Action? OnClick { get; init; }
    /// toggle: bool, number: double, textbox and choice: string
    public Action<object>? OnChange { get; init; }
}

/// a button on the plugin bar (next to the map list)
public sealed record BarButtonSpec(string Label, string? Tip, bool Active, Action OnClick);

/// a floating panel over the map (like the tool side panel's look)
/// Footer: pieces pinned under the content, out of its scrolling (the details
/// of what was clicked), or null. Header: pieces pinned over the content, under
/// the title, out of its scrolling (search boxes, the panel's own controls), or null
/// Scale: everything in it (text, cells, controls) this many times its usual
/// size, 1 to 2 (a character sheet at 1.25: bigger text that reads at a glance)
public sealed record PanelSpec(string Title, double Width, List<UiNode> Content, List<UiNode>? Footer = null, List<UiNode>? Header = null, double Scale = 1);

/// a setting in an addon's settings category. Kind: section, toggle,
/// number, text, choice, color
public sealed class SettingSpec
{
    public static readonly string[] Kinds = ["section", "toggle", "number", "text", "choice", "color"];
    public string Kind { get; init; } = "toggle";
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string? Hint { get; init; }
    public JsonNode? Default { get; init; }
    public double Min { get; init; } = -999999;
    public double Max { get; init; } = 999999;
    public List<string> Options { get; init; } = new();
}

public sealed record SettingsCategorySpec(string Title, List<SettingSpec> Items);

/// a section at the end of the pawn menu (a placed pawn's side panel)
/// Order: lower comes first (default 100); equal ones in the order addons start
public sealed record PawnSectionSpec(string Title, Func<PawnInfo, List<UiNode>> Build, double Order = 100);

/// a grid cell's look (user, Dec 14: the addon says where icons go, the
/// colors, corners, borders, and shapes of its own). places and sizes are
/// fractions of the cell: (0, 0) its top left, (1, 1) its bottom right.
/// colors are "#rrggbb" or "#rrggbbaa". the app draws it; nothing runs in Lua
public sealed class CellStyle
{
    public static readonly string[] Fields = ["fill", "text_color", "sub_color", "text_align", "corners", "corner_size", "border", "selected_border", "icons", "shapes", "hover"];
    public static readonly string[] CornerNames = ["top_left", "top_right", "bottom_left", "bottom_right"];
    public static readonly string[] ShapeKinds = ["rect", "triangle", "circle", "line"];
    public static readonly string[] Dashes = ["solid", "dashed", "dotted"];

    /// the background: "#rrggbb" a faint tint (text stays readable), "#rrggbbaa" as given
    public string? Fill { get; init; }
    public string? TextColor { get; init; }
    public string? SubColor { get; init; }
    /// "left" or "center"
    public string? TextAlign { get; init; }
    /// a triangle in each named corner (CornerNames), drawn over the fill
    public Dictionary<string, string>? Corners { get; init; }
    /// a corner triangle's legs, as a fraction of the cell's height (0.35)
    public double? CornerSize { get; init; }
    public CellBorder? Border { get; init; }
    /// the border of the picked cell (active)
    public CellBorder? SelectedBorder { get; init; }
    public List<CellIcon>? Icons { get; init; }
    public List<CellShape>? Shapes { get; init; }
    /// what changes while the mouse is over the cell
    public CellStyle? Hover { get; init; }

    /// over's fields win; corners and borders field by field
    public static CellStyle? Merge(CellStyle? under, CellStyle? over)
    {
        if (under is null) return over;
        if (over is null) return under;
        Dictionary<string, string>? corners = under.Corners is null ? over.Corners : over.Corners is null ? under.Corners
            : new Dictionary<string, string>(under.Corners).Also(d => { foreach (var (k, v) in over.Corners) d[k] = v; });
        return new CellStyle
        {
            Fill = over.Fill ?? under.Fill, TextColor = over.TextColor ?? under.TextColor, SubColor = over.SubColor ?? under.SubColor,
            TextAlign = over.TextAlign ?? under.TextAlign, Corners = corners, CornerSize = over.CornerSize ?? under.CornerSize,
            Border = CellBorder.Merge(under.Border, over.Border), SelectedBorder = CellBorder.Merge(under.SelectedBorder, over.SelectedBorder),
            Icons = over.Icons ?? under.Icons, Shapes = over.Shapes ?? under.Shapes, Hover = Merge(under.Hover, over.Hover),
        };
    }
}

public sealed record CellBorder(string? Color, double? Width, string? Dash)
{
    public static CellBorder? Merge(CellBorder? under, CellBorder? over) =>
        under is null ? over : over is null ? under : new(over.Color ?? under.Color, over.Width ?? under.Width, over.Dash ?? under.Dash);
}

/// an icon at (X, Y), its center, Size pixels
public sealed record CellIcon(string Icon, double X, double Y, double Size, string? Color);

/// a shape in cell fractions. rect and circle: Coords = x, y, w, h (circle:
/// the ellipse in that box); line: x1, y1, x2, y2; triangle: x1, y1, x2, y2,
/// x3, y3. Filled (rect, circle, triangle) or an outline Width pixels wide
/// (a line is always Width wide). Over: drawn over the text, not under it
public sealed record CellShape(string Kind, IReadOnlyList<double> Coords, string Color, double Width, bool Filled, bool Over);

static class CollectionAlso
{
    public static T Also<T>(this T t, Action<T> act) { act(t); return t; }
}
