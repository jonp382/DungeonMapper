using System;
using System.Collections.Generic;
using System.Linq;

namespace DungeonMapper.Models;

/// one undo step: the whole campaign's state after an action, its name and
/// when it happened. parts that did not change share the previous step's
/// string, so a step costs only what it changed.
public sealed class UndoStep
{
    public required string Name { get; init; }
    public required DateTime Time { get; init; }
    public required IReadOnlyDictionary<string, string> Parts { get; init; }
    /// the part keys that differ from the step before (empty for the first)
    public required IReadOnlySet<string> Changed { get; init; }
}

/// campaign-wide undo and redo: one timeline for every map, the pawn library,
/// formations, object types and pictures, presets and the map list (see
/// Agent.md "Campaign Undo Design"). a state is a set of named parts, each a
/// json string ("maps", "map:<id>", "library", "objects", "presets", "plugins"). a commit
/// compares the new parts with the current step's and only records a step when
/// something changed. old steps are dropped when the stored text goes over the
/// memory budget, the current step always stays.
public sealed class CampaignHistory
{
    public const string MapListPart = "maps", LibraryPart = "library", ObjectsPart = "objects", PresetsPart = "presets",
        PluginsPart = "plugins";
    public const string MapPrefix = "map:";
    public static string MapPart(int id) => MapPrefix + id;
    public static bool IsMapPart(string key, out int id)
    {
        id = 0;
        return key.StartsWith(MapPrefix, StringComparison.Ordinal) && int.TryParse(key.AsSpan(MapPrefix.Length), out id);
    }

    private readonly List<UndoStep> _steps = new();
    private int _index = -1;
    // each stored string counted once however many steps share it
    private readonly Dictionary<string, int> _refs = new(ReferenceEqualityComparer.Instance);
    private long _bytes;

    /// the memory budget in bytes for stored steps
    public long MaxBytes { get; set; } = 250L * 1024 * 1024;
    /// the clock, swappable for tests
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public bool CanUndo => _index > 0;
    public bool CanRedo => _index >= 0 && _index < _steps.Count - 1;
    /// the step undo would take back, or null
    public UndoStep? UndoStep => CanUndo ? _steps[_index] : null;
    /// the step redo would apply, or null
    public UndoStep? RedoStep => CanRedo ? _steps[_index + 1] : null;
    /// the current state's parts
    public IReadOnlyDictionary<string, string>? Current => _index >= 0 ? _steps[_index].Parts : null;
    /// steps that can be undone, and the stored text in bytes
    public int UndoCount => Math.Max(0, _index);
    public int StepCount => _steps.Count;
    public long Bytes => _bytes;

    /// starts a fresh timeline at this state (load, new campaign)
    public void Initialize(IReadOnlyDictionary<string, string> parts)
    {
        _steps.Clear();
        _refs.Clear();
        _bytes = 0;
        var copy = new Dictionary<string, string>(parts);
        foreach (var v in copy.Values) AddRef(v);
        _steps.Add(new UndoStep { Name = "", Time = Now(), Parts = copy, Changed = new HashSet<string>() });
        _index = 0;
    }

    /// the part keys that differ between the current state and parts
    public HashSet<string> Diff(IReadOnlyDictionary<string, string> parts)
    {
        var cur = Current ?? new Dictionary<string, string>();
        var changed = new HashSet<string>();
        foreach (var (k, v) in parts)
            if (!cur.TryGetValue(k, out var old) || !string.Equals(old, v, StringComparison.Ordinal)) changed.Add(k);
        foreach (var k in cur.Keys)
            if (!parts.ContainsKey(k)) changed.Add(k);
        return changed;
    }

    /// records the state after an action. expected says which parts the
    /// action meant to change; other changed parts (edits nobody committed)
    /// go first as their own step, named by unexpectedName. null expected
    /// takes every change as the action's. returns false when nothing changed.
    public bool Commit(string name, IReadOnlyDictionary<string, string> parts,
        Func<string, bool>? expected = null, Func<IReadOnlySet<string>, string>? unexpectedName = null)
    {
        if (_index < 0) { Initialize(parts); return false; }
        var changed = Diff(parts);
        if (changed.Count == 0) return false;
        if (expected is not null)
        {
            var stray = changed.Where(k => !expected(k)).ToHashSet();
            if (stray.Count > 0 && stray.Count < changed.Count)
            {
                // the stray parts at their new value, the rest as they were
                var mid = new Dictionary<string, string>(Current!);
                foreach (var k in stray)
                    if (parts.TryGetValue(k, out var v)) mid[k] = v; else mid.Remove(k);
                Push(unexpectedName?.Invoke(stray) ?? "edit", mid, stray);
                changed.ExceptWith(stray);
            }
        }
        Push(name, parts, changed);
        return true;
    }

    private void Push(string name, IReadOnlyDictionary<string, string> parts, HashSet<string> changed)
    {
        // drop the redo branch
        for (int i = _steps.Count - 1; i > _index; i--) Release(_steps[i]);
        _steps.RemoveRange(_index + 1, _steps.Count - _index - 1);
        // share unchanged strings with the current step
        var cur = _steps[_index].Parts;
        var stored = new Dictionary<string, string>(parts.Count);
        foreach (var (k, v) in parts)
            stored[k] = !changed.Contains(k) && cur.TryGetValue(k, out var old) ? old : v;
        foreach (var v in stored.Values) AddRef(v);
        _steps.Add(new UndoStep { Name = name, Time = Now(), Parts = stored, Changed = changed });
        _index = _steps.Count - 1;
        Trim();
    }

    /// drops the oldest steps while over budget, never the current one
    public void Trim()
    {
        while (_bytes > MaxBytes && _index > 0)
        {
            Release(_steps[0]);
            _steps.RemoveAt(0);
            _index--;
        }
    }

    /// moves back one step. returns the state to restore and the parts that
    /// change, or null when there is nothing to undo
    public (IReadOnlyDictionary<string, string> parts, IReadOnlySet<string> changed)? Undo()
    {
        if (!CanUndo) return null;
        var changed = _steps[_index].Changed;
        _index--;
        return (_steps[_index].Parts, changed);
    }

    public (IReadOnlyDictionary<string, string> parts, IReadOnlySet<string> changed)? Redo()
    {
        if (!CanRedo) return null;
        _index++;
        return (_steps[_index].Parts, _steps[_index].Changed);
    }

    private void AddRef(string s)
    {
        if (_refs.TryGetValue(s, out int n)) { _refs[s] = n + 1; return; }
        _refs[s] = 1;
        _bytes += Size(s);
    }

    private void Release(UndoStep step)
    {
        foreach (var s in step.Parts.Values)
        {
            if (!_refs.TryGetValue(s, out int n)) continue;
            if (n > 1) { _refs[s] = n - 1; continue; }
            _refs.Remove(s);
            _bytes -= Size(s);
        }
    }

    // a .net string: two bytes a char plus the object header
    private static long Size(string s) => 2L * s.Length + 24;
}
