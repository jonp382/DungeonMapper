using System;
using System.Collections.Generic;
using System.Linq;

namespace DungeonMapper.Models;

/// Status turns. Each status on a pawn has turns left (-1 = permanent). The
/// combat addon (addons/combat) counts them down on each pawn's turn through
/// an addon map edit (IPawnEdits); the ones that reach 0 wear off.
public static class TurnTracker
{
    public const int MaxTurns = 999;

    /// a status's turns: -1 (permanent) or 1 to MaxTurns; 0 and other
    /// negatives become permanent
    public static int CleanTurns(int turns) => turns >= 1 ? Math.Min(turns, MaxTurns) : -1;

    /// a numbered status's highest number
    public const int MaxNumber = 99;

    /// a status's number: 0 (not numbered) or 1 to MaxNumber
    public static int CleanNumber(int n) => Math.Clamp(n, 0, MaxNumber);

    /// one status that wore off: where the pawn stands and which status
    public readonly record struct WoreOff(CellKey Cell, string Name);

    /// counts down the timed statuses of these pawns by one turn; the ones
    /// reaching 0 are removed and returned. numberDrops: the numbered statuses
    /// whose number drops by one each turn too (frightened 2 -> 1, status
    /// presets); one whose number reaches 0 is removed as well
    public static List<WoreOff> Tick(IEnumerable<Pawn> pawns, Func<string, bool>? numberDrops = null)
    {
        var gone = new List<WoreOff>();
        foreach (var p in pawns)
        {
            var ended = new List<PawnStatusEntry>();
            foreach (var s in p.Statuses)
            {
                if (s.Turns > 0) s.Turns--;
                bool dropped = s.Number > 0 && numberDrops?.Invoke(s.Name) == true && --s.Number == 0;
                if (s.Turns == 0 || dropped) ended.Add(s);
            }
            foreach (var s in ended) gone.Add(new WoreOff(p.Cell, s.Name));
            p.Statuses.RemoveAll(ended.Contains);
        }
        return gone;
    }

    /// removes every timed status of these pawns (permanent ones stay)
    public static List<WoreOff> ClearTimed(IEnumerable<Pawn> pawns)
    {
        var gone = new List<WoreOff>();
        foreach (var p in pawns)
        {
            foreach (var s in p.Statuses.Where(s => s.Turns > 0)) gone.Add(new WoreOff(p.Cell, s.Name));
            p.Statuses.RemoveAll(s => s.Turns > 0);
        }
        return gone;
    }

    /// what wore off between two copies of a map the players were sent
    /// (their app shows the "wore off" text): a status with 1 turn left that
    /// is gone from a pawn still there (same pawn id), or one whose number
    /// was about to drop to 0 (numberDrops, as in Tick)
    public static List<WoreOff> Diff(MapDocument before, MapDocument after, Func<string, bool>? numberDrops = null)
    {
        var gone = new List<WoreOff>();
        var now = after.Pawns.Values.ToDictionary(p => p.Id);
        foreach (var p in before.Pawns.Values)
        {
            if (!now.TryGetValue(p.Id, out var q)) continue;
            foreach (var s in p.Statuses.Where(s => s.Turns == 1 || (s.Number == 1 && numberDrops?.Invoke(s.Name) == true)))
                if (!q.HasStatus(s.Name)) gone.Add(new WoreOff(q.Cell, s.Name));
        }
        return gone;
    }
}
