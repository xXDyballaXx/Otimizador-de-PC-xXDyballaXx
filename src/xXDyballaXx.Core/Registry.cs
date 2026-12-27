using Microsoft.Win32;

namespace xXDyballaXx.Core;

public enum RegHive { CurrentUser, LocalMachine }
public enum RegKind { DWord, Binary, Text, Other }

/// <summary>Valor em forma de texto, para poder ser salvo no histórico (DWord em decimal, binário em hexadecimal).</summary>
public sealed record RegValue(RegKind Kind, string Data)
{
    public static RegValue DWord(int v) => new(RegKind.DWord, v.ToString());
    public static RegValue Binary(byte[] v) => new(RegKind.Binary, Convert.ToHexString(v));
    public static RegValue Text(string v) => new(RegKind.Text, v);
    public int? AsInt() => Kind == RegKind.DWord && int.TryParse(Data, out var i) ? i : null;
    public byte[]? AsBytes() => Kind == RegKind.Binary ? Convert.FromHexString(Data) : null;
}

public interface IRegistryStore
{
    RegValue? Get(RegHive hive, string path, string name);
    void Set(RegHive hive, string path, string name, RegValue value);
    void Delete(RegHive hive, string path, string name);
    IReadOnlyList<string> ValueNames(RegHive hive, string path);
    IReadOnlyList<string> SubKeys(RegHive hive, string path);
}

public sealed class WindowsRegistry : IRegistryStore
{
    static RegistryKey Root(RegHive h) => h == RegHive.CurrentUser ? Registry.CurrentUser : Registry.LocalMachine;

    static RegistryKey? Open(RegHive h, string path)
    {
        try { return Root(h).OpenSubKey(path); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    public RegValue? Get(RegHive hive, string path, string name)
    {
        using var k = Open(hive, path);
        var v = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return v switch
        {
            null => null,
            int i => RegValue.DWord(i),
            byte[] b => RegValue.Binary(b),
            string s => RegValue.Text(s),
            _ => new(RegKind.Other, v.ToString() ?? "")
        };
    }

    public void Set(RegHive hive, string path, string name, RegValue value)
    {
        using var k = Root(hive).CreateSubKey(path, true);
        switch (value.Kind)
        {
            case RegKind.DWord: k.SetValue(name, int.Parse(value.Data), RegistryValueKind.DWord); break;
            case RegKind.Binary: k.SetValue(name, value.AsBytes()!, RegistryValueKind.Binary); break;
            // O aplicativo só grava DWord e Binary; outros tipos não são tocados.
            default: throw new NotSupportedException("Tipo de valor não suportado: " + value.Kind);
        }
    }

    public void Delete(RegHive hive, string path, string name)
    {
        using var k = Root(hive).OpenSubKey(path, true);
        k?.DeleteValue(name, false);
    }

    public IReadOnlyList<string> ValueNames(RegHive hive, string path)
    {
        using var k = Open(hive, path);
        return k?.GetValueNames() ?? [];
    }

    public IReadOnlyList<string> SubKeys(RegHive hive, string path)
    {
        using var k = Open(hive, path);
        return k?.GetSubKeyNames() ?? [];
    }
}

/// <summary>
/// Registro simulado: grava só na memória. Se receber um registro de base, lê dele o que ainda não foi alterado
/// (assim a simulação mostra o estado verdadeiro do PC sem nunca escrever nele).
/// </summary>
public sealed class SimulatedRegistry(IRegistryStore? readOnlyBase = null) : IRegistryStore
{
    readonly Lock _lock = new();
    readonly Dictionary<(RegHive, string, string), RegValue?> _data = new(KeyComparer.Instance);

    public RegValue? Get(RegHive hive, string path, string name)
    {
        lock (_lock)
            return _data.TryGetValue((hive, path, name), out var v) ? v : readOnlyBase?.Get(hive, path, name);
    }

    public void Set(RegHive hive, string path, string name, RegValue value) { lock (_lock) _data[(hive, path, name)] = value; }
    public void Delete(RegHive hive, string path, string name) { lock (_lock) _data[(hive, path, name)] = null; }

    public IReadOnlyList<string> ValueNames(RegHive hive, string path)
    {
        lock (_lock)
        {
            var names = new HashSet<string>(readOnlyBase?.ValueNames(hive, path) ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var ((h, p, n), v) in _data)
                if (h == hive && p.Equals(path, StringComparison.OrdinalIgnoreCase))
                    if (v is null) names.Remove(n); else names.Add(n);
            return [.. names];
        }
    }

    public IReadOnlyList<string> SubKeys(RegHive hive, string path)
    {
        lock (_lock)
        {
            var names = new HashSet<string>(readOnlyBase?.SubKeys(hive, path) ?? [], StringComparer.OrdinalIgnoreCase);
            var prefix = path + "\\";
            foreach (var ((h, p, _), v) in _data)
                if (h == hive && v is not null && p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    names.Add(p[prefix.Length..].Split('\\')[0]);
            return [.. names];
        }
    }

    sealed class KeyComparer : IEqualityComparer<(RegHive, string, string)>
    {
        public static readonly KeyComparer Instance = new();
        public bool Equals((RegHive, string, string) a, (RegHive, string, string) b) =>
            a.Item1 == b.Item1 && a.Item2.Equals(b.Item2, StringComparison.OrdinalIgnoreCase) && a.Item3.Equals(b.Item3, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((RegHive, string, string) k) =>
            HashCode.Combine(k.Item1, k.Item2.ToUpperInvariant(), k.Item3.ToUpperInvariant());
    }
}
