// SoundComfort - registry abstraction (HKEY_LOCAL_MACHINE) so the registrar can be tested anywhere.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core.Registration;

public enum RegValueKind { String, DWord, MultiString, Binary }

public sealed record RegValue(RegValueKind Kind, object Data)
{
    public static RegValue Str(string s) => new(RegValueKind.String, s);
    public static RegValue Dword(int v) => new(RegValueKind.DWord, v);
    public static RegValue Multi(params string[] v) => new(RegValueKind.MultiString, v);

    public string? AsString => Data as string;
    public string[] AsMulti => Data as string[] ?? Array.Empty<string>();
    public bool SameAs(RegValue other) => Kind == other.Kind && Data switch
    {
        string[] a => other.Data is string[] b && a.SequenceEqual(b),
        byte[] a => other.Data is byte[] b && a.SequenceEqual(b),
        _ => Equals(Data, other.Data),
    };
}

/// <summary>All paths are relative to HKEY_LOCAL_MACHINE.</summary>
public interface IRegistryAccess
{
    bool KeyExists(string path);
    IReadOnlyList<string> SubKeys(string path);
    IReadOnlyList<string> ValueNames(string path);
    RegValue? Get(string path, string name);
    void Set(string path, string name, RegValue value);
    void Delete(string path, string name);
    void DeleteKey(string path);
}

/// <summary>In-memory registry used by tests and by the "dry run" diagnostics.</summary>
public sealed class MemoryRegistry : IRegistryAccess
{
    private readonly Dictionary<string, Dictionary<string, RegValue>> _keys = new(StringComparer.OrdinalIgnoreCase);

    private static string Norm(string p) => p.Trim('\\');

    public bool KeyExists(string path) => _keys.ContainsKey(Norm(path));

    public IReadOnlyList<string> SubKeys(string path)
    {
        var prefix = Norm(path) + "\\";
        return _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<string> ValueNames(string path) =>
        _keys.TryGetValue(Norm(path), out var v) ? v.Keys.ToList() : new List<string>();

    public RegValue? Get(string path, string name) =>
        _keys.TryGetValue(Norm(path), out var v) && v.TryGetValue(name, out var r) ? r : null;

    public void Set(string path, string name, RegValue value)
    {
        var p = Norm(path);
        // Create parents like the real registry does.
        var parts = p.Split('\\');
        for (int i = 1; i <= parts.Length; i++)
        {
            var k = string.Join('\\', parts.Take(i));
            if (!_keys.ContainsKey(k)) _keys[k] = new Dictionary<string, RegValue>(StringComparer.OrdinalIgnoreCase);
        }
        _keys[p][name] = value;
    }

    public void CreateKey(string path) => Set(path, "\u0000tmp", RegValue.Str(""));

    public void Delete(string path, string name)
    {
        if (_keys.TryGetValue(Norm(path), out var v)) v.Remove(name);
    }

    public void DeleteKey(string path)
    {
        var p = Norm(path);
        foreach (var k in _keys.Keys.Where(k => k.Equals(p, StringComparison.OrdinalIgnoreCase) ||
                                                k.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            _keys.Remove(k);
    }
}
