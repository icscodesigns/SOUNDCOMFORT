// SoundComfort - tests for device registration on a simulated registry.
// Copyright (c) icscodesings. All rights reserved.
using SoundComfort.Core.Registration;

namespace SoundComfort.Core.Tests;

public class RegistrarTests
{
    private const string Legacy = "{11111111-1111-1111-1111-111111111111}";
    private const string Modern = "{22222222-2222-2222-2222-222222222222}";
    private const string Bare = "{33333333-3333-3333-3333-333333333333}";
    private const string Unplugged = "{44444444-4444-4444-4444-444444444444}";
    private const string VendorGfx = "{AAAAAAAA-0000-0000-0000-000000000001}";
    private const string VendorMfx = "{AAAAAAAA-0000-0000-0000-000000000002}";
    private const string VendorEfx = "{AAAAAAAA-0000-0000-0000-000000000003}";

    private static string Dev(string id) => $@"{EffectRegistrar.RenderRoot}\{id}";
    private static string Fx(string id) => Dev(id) + @"\FxProperties";
    private static string Props(string id) => Dev(id) + @"\Properties";

    private static byte[] SystemTime(int year, int month, int day)
    {
        var b = new byte[16];
        BitConverter.GetBytes((ushort)year).CopyTo(b, 0);
        BitConverter.GetBytes((ushort)month).CopyTo(b, 2);
        BitConverter.GetBytes((ushort)day).CopyTo(b, 6);
        return b;
    }

    private static MemoryRegistry Machine()
    {
        var r = new MemoryRegistry();
        // Legacy Realtek-like speakers with a vendor GFX: the default device.
        r.Set(Dev(Legacy), "DeviceState", RegValue.Dword(1));
        r.Set(Dev(Legacy), "Role:0", new RegValue(RegValueKind.Binary, SystemTime(2026, 11, 20)));
        r.Set(Props(Legacy), EffectRegistrar.FriendlyName, RegValue.Str("Altavoces"));
        r.Set(Props(Legacy), EffectRegistrar.AdapterName, RegValue.Str("Realtek(R) Audio"));
        r.Set(Props(Legacy), EffectRegistrar.DisableSysFx, RegValue.Dword(1));
        r.Set(Fx(Legacy), EffectRegistrar.GfxSlot, RegValue.Str(VendorGfx));
        // Modern device with mode and endpoint effects.
        r.Set(Dev(Modern), "DeviceState", RegValue.Dword(1));
        r.Set(Dev(Modern), "Role:0", new RegValue(RegValueKind.Binary, SystemTime(2026, 1, 2)));
        r.Set(Props(Modern), EffectRegistrar.FriendlyName, RegValue.Str("Auriculares"));
        r.Set(Fx(Modern), EffectRegistrar.MfxSlot, RegValue.Str(VendorMfx));
        r.Set(Fx(Modern), EffectRegistrar.EfxSlot, RegValue.Str(VendorEfx));
        r.Set(Fx(Modern), EffectRegistrar.MfxModes, RegValue.Multi("{B26FEB0D-EC94-477C-9494-D1AB8E753F6E}"));
        // USB device with no effects at all.
        r.Set(Dev(Bare), "DeviceState", RegValue.Dword(1));
        r.Set(Props(Bare), EffectRegistrar.FriendlyName, RegValue.Str("Altavoces USB"));
        // Disconnected device.
        r.Set(Dev(Unplugged), "DeviceState", RegValue.Dword(8));
        r.Set(Props(Unplugged), EffectRegistrar.FriendlyName, RegValue.Str("TV HDMI"));
        return r;
    }

    [Fact]
    public void ListsDevicesWithDefaultFirst()
    {
        var list = new EffectRegistrar(Machine()).Endpoints();
        Assert.Equal(4, list.Count);
        Assert.Equal(Legacy, list[0].Id);
        Assert.True(list[0].IsDefault);
        Assert.Equal("Altavoces (Realtek(R) Audio)", list[0].DisplayName);
        Assert.False(list.Single(e => e.Id == Unplugged).Active);
        Assert.All(list, e => Assert.Equal(EndpointStatus.NotInstalled, e.Status));
    }

    [Theory]
    [InlineData(false, InstallMode.Auto, EffectRegistrar.GfxSlot)]
    [InlineData(false, InstallMode.Alternative, EffectRegistrar.LfxSlot)]
    [InlineData(true, InstallMode.Auto, EffectRegistrar.MfxSlot)]
    [InlineData(true, InstallMode.Alternative, EffectRegistrar.SfxSlot)]
    public void SlotDependsOnDeviceModel(bool modern, InstallMode mode, string expected)
    {
        var names = modern ? new[] { EffectRegistrar.EfxSlot } : new[] { EffectRegistrar.GfxSlot };
        Assert.Equal(expected, EffectRegistrar.ChooseSlot(names, mode));
    }

    [Fact]
    public void InstallOnLegacyDeviceReplacesGfxAndEnablesEnhancements()
    {
        var reg = Machine();
        var r = new EffectRegistrar(reg);
        r.Install(Legacy);
        Assert.Equal(EffectRegistrar.ApoClsid, reg.Get(Fx(Legacy), EffectRegistrar.GfxSlot)!.AsString);
        Assert.Equal(0, reg.Get(Props(Legacy), EffectRegistrar.DisableSysFx)!.Data);
        Assert.Equal(1, reg.Get(EffectRegistrar.AudioPolicyKey, "DisableProtectedAudioDG")!.Data);
        var e = r.Endpoints().Single(x => x.Id == Legacy);
        Assert.Equal(EndpointStatus.Installed, e.Status);
        Assert.Equal(EffectRegistrar.GfxSlot, e.Slot);
    }

    [Fact]
    public void InstallOnModernDeviceUsesMfxAndAddsDefaultMode()
    {
        var reg = Machine();
        new EffectRegistrar(reg).Install(Modern);
        Assert.Equal(EffectRegistrar.ApoClsid, reg.Get(Fx(Modern), EffectRegistrar.MfxSlot)!.AsString);
        Assert.Equal(VendorEfx, reg.Get(Fx(Modern), EffectRegistrar.EfxSlot)!.AsString);  // endpoint effect untouched
        var modes = reg.Get(Fx(Modern), EffectRegistrar.MfxModes)!.AsMulti;
        Assert.Contains(EffectRegistrar.DefaultMode, modes);
        Assert.Equal(2, modes.Length);
    }

    [Fact]
    public void InstallOnDeviceWithoutEffectsCreatesKey()
    {
        var reg = Machine();
        new EffectRegistrar(reg).Install(Bare);
        Assert.Equal(EffectRegistrar.ApoClsid, reg.Get(Fx(Bare), EffectRegistrar.GfxSlot)!.AsString);
    }

    [Theory]
    [InlineData(Legacy)]
    [InlineData(Modern)]
    [InlineData(Bare)]
    public void UninstallRestoresTheDeviceExactly(string id)
    {
        var reg = Machine();
        var before = Snapshot(reg, id);
        var r = new EffectRegistrar(reg);
        r.Install(id);
        r.Uninstall(id);
        Assert.Equal(before, Snapshot(reg, id));
        Assert.False(reg.KeyExists($@"{EffectRegistrar.BackupRoot}\{id}"));
    }

    [Fact]
    public void ReinstallInAnotherModeStillRestoresOriginal()
    {
        var reg = Machine();
        var before = Snapshot(reg, Legacy);
        var r = new EffectRegistrar(reg);
        r.Install(Legacy);
        r.Install(Legacy, InstallMode.Alternative);
        Assert.Equal(EffectRegistrar.ApoClsid, reg.Get(Fx(Legacy), EffectRegistrar.LfxSlot)!.AsString);
        Assert.Equal(VendorGfx, reg.Get(Fx(Legacy), EffectRegistrar.GfxSlot)!.AsString);
        r.Uninstall(Legacy);
        Assert.Equal(before, Snapshot(reg, Legacy));
    }

    [Fact]
    public void RepairReappliesAfterDriverUpdate()
    {
        var reg = Machine();
        var r = new EffectRegistrar(reg);
        r.Install(Legacy, InstallMode.Alternative);
        // A driver update rewrites the device effects and removes ours.
        reg.Set(Fx(Legacy), EffectRegistrar.LfxSlot, RegValue.Str(VendorGfx));
        Assert.Equal(EndpointStatus.NeedsRepair, r.Endpoints().Single(e => e.Id == Legacy).Status);
        var repaired = r.Repair();
        Assert.Equal(new[] { Legacy }, repaired);
        Assert.Equal(EffectRegistrar.ApoClsid, reg.Get(Fx(Legacy), EffectRegistrar.LfxSlot)!.AsString);
        Assert.Equal(EndpointStatus.Installed, r.Endpoints().Single(e => e.Id == Legacy).Status);
    }

    [Fact]
    public void UninstallAllLeavesNothingBehind()
    {
        var reg = Machine();
        var r = new EffectRegistrar(reg);
        r.Install(Legacy);
        r.Install(Modern);
        r.UninstallAll();
        Assert.All(r.Endpoints(), e => Assert.Equal(EndpointStatus.NotInstalled, e.Status));
        Assert.False(reg.KeyExists(EffectRegistrar.BackupRoot));
    }

    [Fact]
    public void UnknownDeviceIsRejected() =>
        Assert.Throws<ArgumentException>(() => new EffectRegistrar(Machine()).Install("{00000000-0000-0000-0000-000000000000}"));

    private static string Snapshot(MemoryRegistry r, string id)
    {
        var parts = new List<string>();
        foreach (var path in new[] { Fx(id), Props(id) })
            foreach (var n in r.ValueNames(path).Where(n => n != "\u0000tmp").OrderBy(n => n))
            {
                var v = r.Get(path, n)!;
                var data = v.Data is string[] a ? string.Join("|", a) : v.Data is byte[] b ? Convert.ToHexString(b) : v.Data.ToString();
                parts.Add($"{path}:{n}={v.Kind}:{data}");
            }
        return string.Join("\n", parts);
    }
}

public class GlobalPolicyTests
{
    private static MemoryRegistry Machine()
    {
        var r = new MemoryRegistry();
        r.Set($@"{EffectRegistrar.RenderRoot}\{{X}}", "DeviceState", RegValue.Dword(1));
        return r;
    }

    [Fact]
    public void PolicyIsRemovedWhenItDidNotExist()
    {
        var reg = Machine();
        var r = new EffectRegistrar(reg);
        r.Install("{X}");
        Assert.Equal(1, reg.Get(EffectRegistrar.AudioPolicyKey, "DisableProtectedAudioDG")!.Data);
        r.UninstallAll();
        Assert.Null(reg.Get(EffectRegistrar.AudioPolicyKey, "DisableProtectedAudioDG"));
    }

    [Fact]
    public void PolicyKeepsTheUsersOriginalValue()
    {
        var reg = Machine();
        reg.Set(EffectRegistrar.AudioPolicyKey, "DisableProtectedAudioDG", RegValue.Dword(0));
        var r = new EffectRegistrar(reg);
        r.Install("{X}");
        r.Install("{X}", InstallMode.Alternative);  // second install must not overwrite the saved original
        r.UninstallAll();
        Assert.Equal(0, reg.Get(EffectRegistrar.AudioPolicyKey, "DisableProtectedAudioDG")!.Data);
    }
}

public class NativeLayoutTests
{
    // A wrong layout silently fails to enable the backup/restore privileges ("Acceso denegado").
#pragma warning disable CA1416
    [Fact]
    public void TokenPrivilegesMatchesWindows() => Assert.Equal(16, WindowsRegistry.TokenPrivilegesSize);
#pragma warning restore CA1416
}
