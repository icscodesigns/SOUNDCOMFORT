// SoundComfort - registers the effect on audio output devices and restores them.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core.Registration;

public enum InstallMode
{
    /// <summary>After the mix: GFX on legacy devices, MFX on devices that use the newer APO model.</summary>
    Auto,
    /// <summary>Alternative position for devices where Auto does not load: LFX or SFX.</summary>
    Alternative,
}

public enum EndpointStatus { NotInstalled, Installed, NeedsRepair }

public sealed record AudioEndpoint(string Id, string Name, string Adapter, bool Active, bool IsDefault, EndpointStatus Status, string? Slot)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Adapter) ? Name : $"{Name} ({Adapter})";
}

public sealed class EffectRegistrar
{
    public const string ApoClsid = "{DC8FCE02-A4B9-4337-9A83-ADCA07D10AB7}";
    public const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    public const string BackupRoot = @"SOFTWARE\SoundComfort\Backup";
    public const string AudioPolicyKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";

    private const string FxKeyGuid = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}";
    public const string LfxSlot = FxKeyGuid + ",1";  // pre-mix (legacy)
    public const string GfxSlot = FxKeyGuid + ",2";  // post-mix (legacy)
    public const string SfxSlot = FxKeyGuid + ",5";  // stream effect
    public const string MfxSlot = FxKeyGuid + ",6";  // mode effect
    public const string EfxSlot = FxKeyGuid + ",7";  // endpoint effect
    private const string ModesGuid = "{d3993a3f-99c2-4402-b5ec-a92a0367664b}";
    public const string SfxModes = ModesGuid + ",5";
    public const string MfxModes = ModesGuid + ",6";
    public const string DefaultMode = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
    public const string DisableSysFx = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    public const string FriendlyName = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";
    public const string AdapterName = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";
    private const string AbsentList = "SoundComfort.Absent";
    private const string ModeValue = "SoundComfort.Mode";

    private static readonly string[] AllSlots = { LfxSlot, GfxSlot, SfxSlot, MfxSlot, EfxSlot };

    private readonly IRegistryAccess _reg;

    public EffectRegistrar(IRegistryAccess registry) => _reg = registry;

    private static string DeviceKey(string id) => $@"{RenderRoot}\{id}";
    private static string FxKey(string id) => $@"{RenderRoot}\{id}\FxProperties";
    private static string PropsKey(string id) => $@"{RenderRoot}\{id}\Properties";
    private static string BackupKey(string id) => $@"{BackupRoot}\{id}";

    public IReadOnlyList<AudioEndpoint> Endpoints()
    {
        var ids = _reg.SubKeys(RenderRoot);
        string? defaultId = DefaultEndpointId(ids);
        var list = new List<AudioEndpoint>();
        foreach (var id in ids)
        {
            var state = _reg.Get(DeviceKey(id), "DeviceState")?.Data;
            bool active = state is int s && (s & 0x1) != 0;
            string name = _reg.Get(PropsKey(id), FriendlyName)?.AsString ?? "Salida de audio";
            string adapter = _reg.Get(PropsKey(id), AdapterName)?.AsString ?? "";
            var slot = AllSlots.FirstOrDefault(sl => IsOurs(_reg.Get(FxKey(id), sl)));
            var status = slot is not null ? EndpointStatus.Installed
                : _reg.KeyExists(BackupKey(id)) ? EndpointStatus.NeedsRepair : EndpointStatus.NotInstalled;
            list.Add(new AudioEndpoint(id, name, adapter, active, id == defaultId, status, slot));
        }
        return list.OrderByDescending(e => e.IsDefault).ThenByDescending(e => e.Active).ThenBy(e => e.Name).ToList();
    }

    /// <summary>The default console device is the active endpoint with the most recent "Role:0" timestamp.</summary>
    private string? DefaultEndpointId(IReadOnlyList<string> ids)
    {
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var id in ids)
        {
            if (_reg.Get(DeviceKey(id), "DeviceState")?.Data is not int s || (s & 1) == 0) continue;
            if (_reg.Get(DeviceKey(id), "Role:0")?.Data is byte[] b && b.Length >= 16)
            {
                var t = SystemTimeToDateTime(b);
                if (t > bestTime) { bestTime = t; best = id; }
            }
        }
        return best;
    }

    private static DateTime SystemTimeToDateTime(byte[] b)
    {
        ushort W(int i) => BitConverter.ToUInt16(b, i * 2);
        try { return new DateTime(W(0), W(1), W(3), W(4), W(5), W(6), W(7)); }
        catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
    }

    private static bool IsOurs(RegValue? v) => string.Equals(v?.AsString, ApoClsid, StringComparison.OrdinalIgnoreCase);

    public static string ChooseSlot(IReadOnlyCollection<string> existingValueNames, InstallMode mode)
    {
        bool newModel = existingValueNames.Contains(SfxSlot) || existingValueNames.Contains(MfxSlot) ||
                        existingValueNames.Contains(EfxSlot);
        return (newModel, mode) switch
        {
            (false, InstallMode.Auto) => GfxSlot,
            (false, InstallMode.Alternative) => LfxSlot,
            (true, InstallMode.Auto) => MfxSlot,
            _ => SfxSlot,
        };
    }

    public const string AppRoot = @"SOFTWARE\SoundComfort";
    private const string PolicyValue = "DisableProtectedAudioDG";
    private const string PolicyBackup = "DisableProtectedAudioDG.Original";

    /// <summary>
    /// Global setting that lets the audio engine load effects not signed by Microsoft.
    /// The value it had before is remembered once and restored by <see cref="UninstallAll"/>.
    /// </summary>
    public void EnsureGlobalPolicy()
    {
        if (_reg.Get(AppRoot, PolicyBackup) is null)
        {
            var original = _reg.Get(AudioPolicyKey, PolicyValue);
            _reg.Set(AppRoot, PolicyBackup, original is null ? RegValue.Str("absent") : original);
        }
        _reg.Set(AudioPolicyKey, PolicyValue, RegValue.Dword(1));
    }

    public void Install(string endpointId, InstallMode mode = InstallMode.Auto)
    {
        if (!_reg.KeyExists(DeviceKey(endpointId))) throw new ArgumentException($"Dispositivo desconocido: {endpointId}");
        // Start from a clean device if it was installed before (e.g. switching mode).
        if (_reg.KeyExists(BackupKey(endpointId))) Uninstall(endpointId);

        var fx = FxKey(endpointId);
        var names = _reg.ValueNames(fx);
        string slot = ChooseSlot(names, mode);
        var touched = new List<(string Path, string Name)> { (fx, slot), (PropsKey(endpointId), DisableSysFx) };
        if (slot == MfxSlot) touched.Add((fx, MfxModes));
        if (slot == SfxSlot) touched.Add((fx, SfxModes));
        Backup(endpointId, touched);
        _reg.Set(BackupKey(endpointId), ModeValue, RegValue.Str(mode.ToString()));

        _reg.Set(fx, slot, RegValue.Str(ApoClsid));
        if (slot == MfxSlot || slot == SfxSlot)
        {
            var modesName = slot == MfxSlot ? MfxModes : SfxModes;
            var modes = _reg.Get(fx, modesName)?.AsMulti ?? Array.Empty<string>();
            if (!modes.Contains(DefaultMode, StringComparer.OrdinalIgnoreCase))
                _reg.Set(fx, modesName, RegValue.Multi(modes.Append(DefaultMode).ToArray()));
        }
        _reg.Set(PropsKey(endpointId), DisableSysFx, RegValue.Dword(0));  // "audio enhancements" on
        EnsureGlobalPolicy();
    }

    private void Backup(string id, List<(string Path, string Name)> touched)
    {
        var bk = BackupKey(id);
        var absent = new List<string>();
        foreach (var (path, name) in touched)
        {
            string key = (path.EndsWith("Properties", StringComparison.Ordinal) && !path.EndsWith("FxProperties", StringComparison.Ordinal) ? "P|" : "F|") + name;
            var current = _reg.Get(path, name);
            if (current is null) absent.Add(key);
            else _reg.Set(bk, key, current);
        }
        _reg.Set(bk, AbsentList, RegValue.Multi(absent.ToArray()));
    }

    public void Uninstall(string endpointId)
    {
        var bk = BackupKey(endpointId);
        if (_reg.KeyExists(bk))
        {
            foreach (var key in _reg.ValueNames(bk).Where(n => n != AbsentList && n != ModeValue))
                _reg.Set(PathFor(endpointId, key), key[2..], _reg.Get(bk, key)!);
            foreach (var key in _reg.Get(bk, AbsentList)?.AsMulti ?? Array.Empty<string>())
                _reg.Delete(PathFor(endpointId, key), key[2..]);
            _reg.DeleteKey(bk);
        }
        // Whatever happened before, never leave our effect behind.
        foreach (var slot in AllSlots)
            if (IsOurs(_reg.Get(FxKey(endpointId), slot))) _reg.Delete(FxKey(endpointId), slot);
    }

    private static string PathFor(string id, string backupKey) => backupKey.StartsWith("P|") ? PropsKey(id) : FxKey(id);

    public void UninstallAll()
    {
        foreach (var id in _reg.SubKeys(RenderRoot)) Uninstall(id);
        _reg.DeleteKey(BackupRoot);
        if (_reg.Get(AppRoot, PolicyBackup) is RegValue original)
        {
            if (original.Kind == RegValueKind.String) _reg.Delete(AudioPolicyKey, PolicyValue);
            else _reg.Set(AudioPolicyKey, PolicyValue, original);
            _reg.Delete(AppRoot, PolicyBackup);
        }
    }

    /// <summary>Re-applies the effect where a driver or Windows update removed it. Returns repaired ids.</summary>
    public IReadOnlyList<string> Repair()
    {
        var repaired = new List<string>();
        foreach (var e in Endpoints().Where(e => e.Status == EndpointStatus.NeedsRepair))
        {
            var mode = Enum.TryParse<InstallMode>(_reg.Get(BackupKey(e.Id), ModeValue)?.AsString, out var m) ? m : InstallMode.Auto;
            // The backup describes the device before us; drop it and install fresh on the current state.
            _reg.DeleteKey(BackupKey(e.Id));
            Install(e.Id, mode);
            repaired.Add(e.Id);
        }
        return repaired;
    }
}
