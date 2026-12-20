using System.Security.Cryptography;
using System.Text;
using Air;

namespace Editor;

public partial class MainWindow
{
    private bool _checkingAirDisk;

    /// <summary>The actions alone, so a .def edited only outside its [Begin Action] blocks reads as unchanged.</summary>
    private static byte[] AirActionsHash(AirFile air) => SHA256.HashData(Encoding.UTF8.GetBytes(AirWriter.Write(air)));

    private static byte[] AirActionsHash(byte[] bytes) => AirActionsHash(AirParser.Parse(AirFile.Decode(bytes).Text));

    /// <summary>
    /// Reloads the animations when their file changed on disk, as palettes do: silently when there are no
    /// unsaved changes here, otherwise only after asking. A .def counts as changed only when its actions did.
    /// </summary>
    private async Task CheckAirFileOnDisk()
    {
        if (_checkingAirDisk || _busy || _air is not { } air || _airPath is not { } path || _airDiskHash is not { } diskHash) return;
        _checkingAirDisk = true;
        try
        {
            if (!File.Exists(path)) return; // deleted or renamed: Save says so
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (IOException) { return; } // still being written: the next check sees it
            var hash = SHA256.HashData(data);
            if (hash.AsSpan().SequenceEqual(diskHash) || (_airSeenDiskHash is { } seen && hash.AsSpan().SequenceEqual(seen))) return;
            // Asking or not, the change counts as seen, so one change prompts once
            _airSeenDiskHash = hash;

            AirFile loaded;
            try
            {
                var (text, encoding, legacyName) = AirFile.Decode(data);
                loaded = AirParser.Parse(text);
                loaded.TextEncoding = encoding;
                loaded.LegacyEncodingName = legacyName;
            }
            catch (Exception ex)
            {
                CrashLog.Write($"CheckAirFileOnDisk {path}", ex);
                return;
            }
            byte[]? actionsHash = null;
            if (_airEmbeddedInDef)
            {
                if (loaded.Actions.Count == 0)
                {
                    CrashLog.Error("CheckAirFileOnDisk", $"{path} has no [Begin Action] blocks now; not reloaded");
                    return;
                }
                actionsHash = AirActionsHash(loaded);
                // Edited outside its actions: nothing to reload, and Save splices the actions into the file as it is then
                if (_airDiskActionsHash is { } known && actionsHash.AsSpan().SequenceEqual(known)) return;
            }

            var doc = _doc;
            if (_airDirty && !await Dialogs.Confirm(this, "Animation File Changed on Disk",
                    $"{Path.GetFileName(path)} changed on disk, and it has unsaved changes here. Reload it from disk?", "Reload"))
                return;
            if (!ReferenceEquals(_doc, doc) || !ReferenceEquals(_air, air)) return; // another tab or file took over while asking

            ReloadAirFromDisk(loaded, hash, actionsHash);
            CrashLog.Trace($"[air] reloaded from disk: {path}");
            StatusText.Text = $"Reloaded {Path.GetFileName(path)} from disk.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("CheckAirFileOnDisk", ex);
        }
        finally
        {
            _checkingAirDisk = false;
        }
    }

    /// <summary>One undo step; undoing it leaves the animations unsaved, since they no longer match the file.
    /// The shown action and frame stay when the reloaded file still has them.</summary>
    private void ReloadAirFromDisk(AirFile loaded, byte[] hash, byte[]? actionsHash)
    {
        var before = (Air: _air!, Hash: _airDiskHash, ActionsHash: _airDiskActionsHash, DefActions: _airDefSourceActions);
        var after = (Air: loaded, Hash: (byte[]?)hash, ActionsHash: actionsHash,
            DefActions: _airEmbeddedInDef ? new List<AnimationAction>(loaded.Actions) : new List<AnimationAction>());

        void Apply((AirFile Air, byte[]? Hash, byte[]? ActionsHash, List<AnimationAction> DefActions) s)
        {
            int? number = _action?.Number;
            int frame = FrameList.SelectedIndex;
            (_air, _airDiskHash, _airDiskActionsHash, _airDefSourceActions) = s;
            ApplyLoadedAir(focus: false);
            if (number is { } n && s.Air.Actions.FirstOrDefault(a => a.Number == n) is { } same)
            {
                SelectAction(same);
                if (frame >= 0 && frame < same.Elements.Count) FrameList.SelectedIndex = frame;
            }
        }

        _undo.Do("reload animations", () => Apply(after), () => Apply(before));
        MarkAirDirty(); // tags the step as an animation change
        _undo.MarkSaved(AirKind);
        _airDirty = false;
        UpdateTitle();
        SyncSaveMenu();
    }
}
