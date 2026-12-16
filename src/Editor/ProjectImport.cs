namespace Editor;

/// <summary>What Import from Project does with picked items whose number is already used.</summary>
public enum ImportConflictChoice { Skip, KeepBoth, Overwrite }

/// <summary>
/// Import from Project's numbering: which picked items clash, and where each one goes.
/// Items are group,index keys; actions use group 0 and their number as the index.
/// </summary>
internal static class ProjectImport
{
    public enum StepKind { Add, Overwrite, Skip }

    /// <summary>What happens to one picked item. GroupFull marks a Keep both that found no free number.</summary>
    public readonly record struct Step(StepKind Kind, int Group, int Index, bool GroupFull = false);

    /// <summary>The first free number after `after`, wrapping to the lowest free one; 65536 when none is left.</summary>
    public static int NextFreeNumber(HashSet<int> used, int after)
    {
        for (int n = Math.Max(0, after + 1); n <= 65535; n++) if (!used.Contains(n)) return n;
        for (int n = 0; n <= Math.Min(after, 65535); n++) if (!used.Contains(n)) return n;
        return 65536;
    }

    /// <summary>Picked keys already in the target, or repeated in the pick, in pick order and once each.</summary>
    public static List<(int Group, int Index)> Clashes(IReadOnlyList<(int Group, int Index)> picked,
        IEnumerable<(int Group, int Index)> existing)
    {
        var taken = existing.ToHashSet();
        var listed = new HashSet<(int, int)>();
        var clashes = new List<(int Group, int Index)>();
        foreach (var key in picked)
            if (!taken.Add(key) && listed.Add(key)) clashes.Add(key);
        return clashes;
    }

    /// <summary>
    /// One step per picked item, in pick order. Free numbers are added as they are. A taken
    /// number follows the choice; the target counts the items this import added before it, so
    /// a repeated key in the pick is a clash too. Keep both takes the next free number in the
    /// item's group after its own that no other picked item has, so items the popup doesn't list keep their numbers.
    /// </summary>
    public static List<Step> Plan(IReadOnlyList<(int Group, int Index)> picked,
        IEnumerable<(int Group, int Index)> existing, ImportConflictChoice choice)
    {
        var byGroup = new Dictionary<int, HashSet<int>>();
        HashSet<int> Group(int g) => byGroup.TryGetValue(g, out var set) ? set : byGroup[g] = [];
        foreach (var (g, i) in existing) Group(g).Add(i);
        // Keep both also avoids every picked number, so it never takes one another picked item needs
        var avoid = new Dictionary<int, HashSet<int>>();
        HashSet<int> Avoid(int g) => avoid.TryGetValue(g, out var set) ? set : avoid[g] = [.. Group(g)];
        foreach (var (g, i) in picked) Avoid(g).Add(i);

        var steps = new List<Step>(picked.Count);
        foreach (var (g, i) in picked)
        {
            var used = Group(g);
            if (used.Add(i)) { steps.Add(new(StepKind.Add, g, i)); continue; }
            switch (choice)
            {
                case ImportConflictChoice.Overwrite:
                    steps.Add(new(StepKind.Overwrite, g, i));
                    break;
                case ImportConflictChoice.KeepBoth:
                    int n = NextFreeNumber(Avoid(g), i);
                    if (n > 65535) { steps.Add(new(StepKind.Skip, g, i, GroupFull: true)); break; }
                    used.Add(n);
                    Avoid(g).Add(n);
                    steps.Add(new(StepKind.Add, g, n));
                    break;
                default:
                    steps.Add(new(StepKind.Skip, g, i));
                    break;
            }
        }
        return steps;
    }
}
