using System.Globalization;

namespace Air;

/// <summary>
/// Reads .air text. The format is line-based: [Begin Action n] starts an action,
/// Clsn lines declare collision boxes, Loopstart marks the loop point, and a
/// line beginning with a digit or minus sign is an element. In a .def, another
/// section header ends the current action so its configuration lines are ignored.
///
/// Ikemen adds several things MUGEN never had: scale and angle fields, a richer
/// set of blend spellings, "Copy Action", and interpolation hints. They are
/// parsed and preserved even though nothing here acts on them yet, because
/// dropping them would quietly damage a file on save.
/// </summary>
public static class AirParser
{
    public static AirFile Parse(string text)
    {
        var file = new AirFile();
        file.CrLineEndings = text.Contains('\r');
        AnimationAction? action = null;
        var headerLines = new List<string>();
        // The previous line's comment, but only when that line was nothing but
        // a comment — used for an action's name, which should be exactly the
        // line immediately above [Begin Action], not "whichever comment line
        // was most recently seen".
        string? adjacentComment = null;

        // A non-default Clsn declaration applies to the next element only; the
        // engine resets to the action's default after every element.
        List<ClsnBox> currentAttack = [], currentHurt = [];
        bool useDefaultAttack = true, useDefaultHurt = true;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        // Comment lines waiting for the next frame, which they belong to. lastIsName: the last entry was the
        // previous line, comment-only, so it may still turn out to be the next action's name.
        var pending = new List<string>();
        bool lastIsName = false;
        void Moved(string c) { pending.Add(c); action!.MovedComments++; }
        // Comment-only lines in pending, and how many were there at the run's first Clsn/Loopstart/Interpolate
        // line and at its last line written before trailing comments (Clsn default, Copy Action); -1 if none.
        int own = 0, ownAtFirstPrefix = -1, ownAtLastKept = -1;
        void Prefix(bool keptAtEnd)
        {
            if (ownAtFirstPrefix < 0) ownAtFirstPrefix = own;
            if (keptAtEnd) ownAtLastKept = own;
        }
        void ResetRun() { own = 0; ownAtFirstPrefix = ownAtLastKept = -1; }
        var withLoopstart = new HashSet<AnimationAction>();
        var contentLines = new Dictionary<AnimationAction, int>(); // non-comment lines in each action, header excluded
        // Ends the action: comments left over sit after its last frame.
        void Close(bool dropName)
        {
            // A frame's own Clsn block with no frame after it is never written.
            if (action is not null && !useDefaultAttack) action.DroppedLines += 1 + currentAttack.Count;
            if (action is not null && !useDefaultHurt) action.DroppedLines += 1 + currentHurt.Count;
            // Trailing comments are written after the trailing defaults, so those above one move.
            if (action is not null && ownAtLastKept > 0) action.ReorderedComments += ownAtLastKept;
            ResetRun();
            if (dropName) pending.RemoveAt(pending.Count - 1);
            action?.TrailingComments.AddRange(pending);
            pending.Clear();
        }

        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var (line, comment) = StripComment(raw);
            var rawComment = RawComment(raw); // kept as written, empty ";" lines included
            bool nameBefore = lastIsName;
            lastIsName = false;
            bool sectionHeader = line.StartsWith('[');
            bool header = sectionHeader && IsActionHeader(line);

            // Before the first action: comment and blank lines are the file header, kept line for
            // line as written. Any other line (a .def's own sections) starts the header over.
            if (action is null && !header)
            {
                if (line.Length == 0) headerLines.Add(raw.TrimEnd('\r'));
                else headerLines.Clear();
            }

            // A genuinely blank line breaks adjacency: a comment above it isn't the next action's name.
            if (raw.Trim().Length == 0)
            {
                adjacentComment = null;
                continue;
            }
            // Inside an action, a comment-only line waits for the next frame, and may be the next action's name.
            if (action is not null && rawComment is not null && line.Length == 0)
            {
                pending.Add(rawComment);
                own++;
                lastIsName = true;
            }

            if (line.Length == 0)
            {
                // A comment-only line directly above a header is that action's
                // name, whatever it says — an empty ";" is an empty name and a
                // "----" rule is a name too, so saving leaves such a line where
                // the file had it instead of moving it to another action.
                adjacentComment = comment;
                continue;
            }

            // Any other real content line breaks adjacency to whatever
            // [Begin Action] might come next, whether or not this turns out to
            // be one — captured before resetting, for that line to use below.
            var adjacent = adjacentComment;
            adjacentComment = null;

            if (sectionHeader)
            {
                if (header)
                {
                    // The comment line right above becomes this action's name, not the previous one's comment.
                    Close(adjacent is not null && nameBefore);
                    // First action: the lines above it are the file header, except its own name line
                    // (always the line right before, when there is one).
                    if (action is null)
                    {
                        if (adjacent is not null && headerLines.Count > 0) headerLines.RemoveAt(headerLines.Count - 1);
                        file.Header.AddRange(headerLines);
                    }
                    int number = ParseActionNumber(line, out bool capped);
                    action = new AnimationAction
                    {
                        Number = number,
                        NumberCapped = capped,
                        Comments = adjacent is { } a ? [a] : [],
                        HeaderComment = rawComment, // "[Begin Action 200] ; jab"
                    };
                    file.Actions.Add(action);
                    currentAttack = currentHurt = [];
                    useDefaultAttack = useDefaultHurt = true;
                }
                else
                {
                    Close(adjacent is not null && nameBefore);
                    action = null;
                    currentAttack = currentHurt = [];
                    useDefaultAttack = useDefaultHurt = true;
                }
                continue;
            }

            if (action is null) continue;

            var lower = line.ToLowerInvariant();
            contentLines[action] = contentLines.GetValueOrDefault(action) + 1;

            if (lower.StartsWith("copy action "))
            {
                string target = line[12..].Trim();
                bool readable = TryInt(target, out int n);
                action.CopyAction = readable ? n : -1;
                action.CopyActionText = readable ? null : target;
                Prefix(keptAtEnd: true);
                if (rawComment is not null) Moved(rawComment);
                continue;
            }
            if (lower.StartsWith("loopstart"))
            {
                if (!withLoopstart.Add(action)) action.DroppedLines++; // only the last one is written
                action.LoopStart = action.Elements.Count;
                Prefix(keptAtEnd: false);
                if (rawComment is not null) Moved(rawComment);
                continue;
            }
            if (lower.StartsWith("interpolate "))
            {
                if (Interpolation(action, lower)?.Add(action.Elements.Count) != true) action.DroppedLines++; // unknown or repeated
                Prefix(keptAtEnd: false);
                if (rawComment is not null) Moved(rawComment);
                continue;
            }
            if (lower.StartsWith("clsn"))
            {
                Prefix(keptAtEnd: lower.Contains("default"));
                if (rawComment is not null) Moved(rawComment);
                int declaration = i;
                ReadClsn(lines, ref i, lower, action, ref currentAttack, ref currentHurt,
                    ref useDefaultAttack, ref useDefaultHurt, (c, ownLine) => { if (ownLine) { pending.Add(c); own++; } else Moved(c); });
                for (int k = declaration + 1; k <= i; k++)
                    if (StripComment(lines[k]).Line.Length > 0) contentLines[action]++; // box lines
                continue;
            }

            // Anything else is an element, but only if it starts like a number.
            if (line[0] is not ('-' or >= '0' and <= '9') || ParseElement(line) is not { } element)
            {
                action.DroppedLines++;
                if (rawComment is not null) Moved(rawComment); // an unreadable line is dropped, its comment kept
                continue;
            }

            element.Attack = [.. useDefaultAttack ? action.DefaultAttack : currentAttack];
            element.Hurt = [.. useDefaultHurt ? action.DefaultHurt : currentHurt];
            element.OwnAttackBoxes = !useDefaultAttack;
            element.OwnHurtBoxes = !useDefaultHurt;
            useDefaultAttack = useDefaultHurt = true;

            element.Comments = [.. pending];
            element.EndComment = rawComment;
            pending.Clear();
            // The frame's comments are written above all its lines, so those below its first one move up.
            if (ownAtFirstPrefix >= 0) action.ReorderedComments += own - ownAtFirstPrefix;
            ResetRun();

            action.Elements.Add(element);
        }
        Close(false);

        foreach (var a in file.Actions)
        {
            if (a.LoopStart >= a.Elements.Count) a.LoopStart = 0; // a loop point past the end is meaningless
            if (a.LoopStart == 0 && withLoopstart.Contains(a)) a.DroppedLines++; // at the start or past the end: not written
            foreach (var set in new[] { a.InterpolateOffset, a.InterpolateScale, a.InterpolateAngle, a.InterpolateBlend })
                if (set.Contains(a.Elements.Count)) a.DroppedLines++; // no frame to interpolate to
            if (a.CopyAction is not null) DropCopiedFrames(a, contentLines.GetValueOrDefault(a));
        }
        return file;
    }

    /// <summary>A Copy Action action saves only its Copy Action line, so every other line in it is dropped.
    /// The frames' comments are kept as trailing comments, in file order.</summary>
    private static void DropCopiedFrames(AnimationAction a, int contentLines)
    {
        var comments = new List<string>();
        foreach (var e in a.Elements)
        {
            comments.AddRange(e.Comments);
            if (e.EndComment is { } c) { comments.Add(c); a.MovedComments++; }
        }
        a.TrailingComments.InsertRange(0, comments);
        a.Elements.Clear();
        a.DefaultAttackSegments.Clear();
        a.DefaultHurtSegments.Clear();
        foreach (var set in new[] { a.InterpolateOffset, a.InterpolateScale, a.InterpolateAngle, a.InterpolateBlend }) set.Clear();
        a.LoopStart = 0;
        a.DroppedLines = contentLines - 1; // all but the one Copy Action line written
        // Those lines are dropped, not rewritten, and the comments stay in file order.
        a.ReorderedComments = a.SwappedBoxCorners = a.WrongTypeClsnLines = a.MisnumberedClsnLines = a.MismatchedClsnCounts = 0;
    }

    private static bool IsActionHeader(string line)
    {
        const string prefix = "[Begin Action";
        return line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && line.Length > prefix.Length
            && (char.IsWhiteSpace(line[prefix.Length]) || line[prefix.Length] == ']');
    }

    private static (string Line, string Comment) StripComment(string raw)
    {
        int semi = raw.IndexOf(';');
        return semi < 0 ? (raw.Trim(), "") : (raw[..semi].Trim(), raw[(semi + 1)..].Trim());
    }

    /// <summary>Everything after the ';' exactly as written (kept comments are written back as ";" + this); null if none.</summary>
    private static string? RawComment(string raw)
    {
        int semi = raw.IndexOf(';');
        return semi < 0 ? null : raw[(semi + 1)..].TrimEnd('\r');
    }

    private static SortedSet<int>? Interpolation(AnimationAction a, string lower) =>
        lower.Contains("offset") ? a.InterpolateOffset
        : lower.Contains("scale") ? a.InterpolateScale
        : lower.Contains("angle") ? a.InterpolateAngle
        : lower.Contains("blend") ? a.InterpolateBlend
        : null;

    /// <summary>The number in an action header, read as Ikemen GO's Atoi does: an optional sign, then digits up to the
    /// first other character, 0 if there are none. Past the 32-bit range it stops at the limit and sets capped.</summary>
    private static int ParseActionNumber(string line, out bool capped)
    {
        capped = false;
        var text = line.AsSpan("[Begin Action".Length).Trim();
        bool negative = text.StartsWith("-");
        if (negative || text.StartsWith("+")) text = text[1..];
        long limit = negative ? -(long)int.MinValue : int.MaxValue;
        long n = 0;
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c)) break;
            n = n * 10 + (c - '0');
            if (n <= limit) continue;
            capped = true;
            n = limit;
            break;
        }
        return (int)(negative ? -n : n);
    }

    /// <summary>
    /// Reads a "Clsn1: n" or "Clsn2Default: n" declaration and the box lines
    /// after it (all of them; n only feeds the lint count). A declaration with
    /// no box lines is meaningful: it clears the boxes rather than
    /// leaving the previous ones in force. A Default declaration starts a new
    /// segment governing from the very next element onward (see
    /// DefaultSegment) — it also governs that next element directly, exactly
    /// as a non-default declaration would.
    /// </summary>
    private static void ReadClsn(string[] lines, ref int i, string lower, AnimationAction action,
        ref List<ClsnBox> currentAttack, ref List<ClsnBox> currentHurt,
        ref bool useDefaultAttack, ref bool useDefaultHurt, Action<string, bool> keepComment)
    {
        int colon = lower.IndexOf(':');
        if (colon < 0 || lower.Length < 5) { action.DroppedLines++; return; }

        bool attack = lower[4] == '1';
        if (!attack && lower[4] != '2') { action.DroppedLines++; return; }

        if (!int.TryParse(lower[(colon + 1)..].Trim(), out int count) || count < 0) { action.DroppedLines++; return; }
        bool isDefault = lower.Contains("default");
        // A second own block before the frame replaces the first, which is never written.
        if (!isDefault && !(attack ? useDefaultAttack : useDefaultHurt))
            action.DroppedLines += 1 + (attack ? currentAttack : currentHurt).Count;

        var boxes = new List<ClsnBox>();
        if (isDefault)
        {
            var segment = new DefaultSegment { At = action.Elements.Count, Boxes = boxes };
            if (attack) action.DefaultAttackSegments.Add(segment); else action.DefaultHurtSegments.Add(segment);
        }
        else
        {
            if (attack) { currentAttack = boxes; useDefaultAttack = false; }
            else { currentHurt = boxes; useDefaultHurt = false; }
        }

        // Every box line under the declaration is read, whatever the count says.
        while (NextBoxLine(lines, i) is { } found)
        {
            // The [n] is ignored (boxes go in file order); count lines where it's off or missing.
            if (found.Number != boxes.Count) action.MisnumberedClsnLines++;
            if (found.Swapped) action.SwappedBoxCorners++;
            // Both engines read the line as the declaration's type and ignore its own (a Clsn1, Clsn3 or bare Clsn line alike).
            if (found.Type != lower[4]) action.WrongTypeClsnLines++;
            boxes.Add(found.Box);
            // The main loop never sees these lines, so their comments are kept here (and whether on a line of their own).
            for (int k = i + 1; k <= found.Line; k++)
                if (RawComment(lines[k]) is { } c) keepComment(c, StripComment(lines[k]).Line.Length == 0);
            i = found.Line;
        }
        if (boxes.Count != count) action.MismatchedClsnCounts++;
    }

    /// <summary>The next box line after line i, skipping blank ones, without consuming anything; null if none.
    /// Number is its [n], or -1 when missing or unreadable. Type is the character after "Clsn" (lowercase), or a space if the line ends there.</summary>
    private static (int Line, ClsnBox Box, int Number, bool Swapped, char Type)? NextBoxLine(string[] lines, int i)
    {
        for (int j = i + 1; j < lines.Length; j++)
        {
            var (next, _) = StripComment(lines[j]);
            if (next.Length == 0) continue;
            if (!next.StartsWith("Clsn", StringComparison.OrdinalIgnoreCase)) return null;
            int eq = next.IndexOf('=');
            if (eq < 0 || ParseBox(next[(eq + 1)..]) is not { } parsed) return null;
            int open = next.IndexOf('['), close = next.IndexOf(']');
            int n = open >= 0 && close > open && close < eq
                && int.TryParse(next[(open + 1)..close].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1;
            char type = next.Length > 4 ? char.ToLowerInvariant(next[4]) : ' ';
            return (j, parsed.Box, n, parsed.Swapped, type);
        }
        return null;
    }

    /// <summary>Reads four numbers and orders them so x1,y1 is the top left.</summary>
    private static (ClsnBox Box, bool Swapped)? ParseBox(string values)
    {
        var parts = Split(values);
        if (parts.Length < 4) return null;
        if (!TryInt(parts[0], out int x1) || !TryInt(parts[1], out int y1) ||
            !TryInt(parts[2], out int x2) || !TryInt(parts[3], out int y2)) return null;

        bool swapped = x1 > x2 || y1 > y2;
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        return (new ClsnBox(x1, y1, x2, y2), swapped);
    }

    /// <summary>
    /// An element is "group, image, offsetX, offsetY, time" with optional flip,
    /// blend, x scale, y scale and angle after it.
    /// </summary>
    private static AnimationElement? ParseElement(string line)
    {
        var parts = Split(line);
        if (parts.Length < 5) return null;
        if (!TryInt(parts[0], out int group) || !TryInt(parts[1], out int index)) return null;
        if (!TryInt(parts[2], out int ox) || !TryInt(parts[3], out int oy)) return null;
        if (!TryInt(parts[4], out int time)) return null;

        var e = new AnimationElement
        {
            Group = group, Index = index,
            OffsetX = ox, OffsetY = oy,
            Duration = time,
        };

        if (parts.Length > 5 && parts[5].Length > 0)
        {
            var flip = parts[5].ToUpperInvariant();
            e.FlipH = flip.Contains('H');
            e.FlipV = flip.Contains('V');
        }
        if (parts.Length > 6 && parts[6].Length > 0) e.Blend = ParseBlend(parts[6]);
        if (parts.Length > 7 && TryFloat(parts[7], out float sx)) e.ScaleX = sx;
        if (parts.Length > 8 && TryFloat(parts[8], out float sy)) e.ScaleY = sy;
        if (parts.Length > 9 && TryFloat(parts[9], out float angle)) e.Angle = angle;
        return e;
    }

    /// <summary>
    /// Reads the blend parameter. MUGEN documents "A", "S", "A1" and
    /// "AS___D___"; Ikemen adds "SA", "SAS___D___" and "SS___D___". Note that a
    /// bare "AS" defaults its destination alpha to 0, not 256, which is what
    /// MUGEN does and is easy to get wrong.
    /// </summary>
    public static Blend ParseBlend(string text)
    {
        var raw = text.Trim();
        if (raw.Length == 0) return Blend.None;

        int start = raw.IndexOfAny(['A', 'S', 'a', 's']);
        if (start < 0) return Blend.None;
        var a = raw[start..].ToLowerInvariant();

        if (a == "a1") return new Blend(BlendMode.Add, 255, 128, raw);
        if (a.StartsWith("sas")) return WithAlpha(BlendMode.SubAdd, a, 3, 255, 255, raw);
        if (a.StartsWith("sa")) return new Blend(BlendMode.SubAdd, 255, 255, raw);
        if (a.StartsWith("as")) return WithAlpha(BlendMode.Add, a, 2, 255, 0, raw);
        if (a.StartsWith("ss")) return WithAlpha(BlendMode.Subtract, a, 2, 255, 255, raw);
        if (a[0] == 'a') return new Blend(BlendMode.Add, 255, 255, raw);
        if (a[0] == 's') return new Blend(BlendMode.Subtract, 255, 255, raw);
        return Blend.None;
    }

    private static Blend WithAlpha(BlendMode mode, string a, int at, int defSrc, int defDst, string raw)
    {
        int src = defSrc, dst = defDst, i = at, n = 0;
        bool any = false;
        for (; i < a.Length && char.IsAsciiDigit(a[i]); i++, any = true) n = n * 10 + (a[i] - '0');
        if (any) src = Math.Min(n, 256);

        if (i < a.Length && a[i] == 'd')
        {
            i++;
            n = 0;
            any = false;
            for (; i < a.Length && char.IsAsciiDigit(a[i]); i++, any = true) n = n * 10 + (a[i] - '0');
            if (any) dst = Math.Min(n, 256);
        }
        return new Blend(mode, src, dst, raw);
    }

    private static string[] Split(string s) => s.Split(',').Select(p => p.Trim()).ToArray();

    private static bool TryInt(string s, out int value) =>
        int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryFloat(string s, out float value) =>
        float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
