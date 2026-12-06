namespace Sff;

/// <summary>
/// Text in header space no engine reads (mugen-unleashed sff.h Sff1Header.comments and Sff2Header.unused; Ikemen GO image.go SffHeader.Read stops before it).
/// Other tools leave their name there; plain saves write the editor's tag.
/// </summary>
internal static class HeaderText
{
    /// <summary>The text up to the first zero byte, or null when there is none</summary>
    public static string? Read(ReadOnlySpan<byte> space)
    {
        int end = space.IndexOf((byte)0);
        if (end < 0) end = space.Length;
        string text = System.Text.Encoding.Latin1.GetString(space[..end]).Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Writes the text as ASCII, cut to leave a closing zero byte; other characters become '?'</summary>
    public static void Write(Span<byte> space, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        int n = Math.Min(text.Length, space.Length - 1);
        for (int i = 0; i < n; i++) space[i] = text[i] < 0x80 ? (byte)text[i] : (byte)'?';
    }
}
