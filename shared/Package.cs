using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace KittyTaskbar;

/// What can go wrong with a package; each gets its own plain sentence in the window.
internal enum Trouble { NoInternet, Limit, NoRelease, BadSignature, BadFile, Disk, Server }

internal sealed class PackageException : Exception
{
    public readonly Trouble Kind;
    public PackageException(Trouble kind, string detail, Exception? inner = null) : base(detail, inner) { Kind = kind; }
}

/// update.json: which version, how large, its SHA-256 and what is new. Only believed after its signature was checked.
[DataContract]
internal sealed class Manifest
{
    [DataMember(Name = "version", IsRequired = true)] public string VersionText = "";
    [DataMember(Name = "size", IsRequired = true)] public long Size;
    [DataMember(Name = "sha256", IsRequired = true)] public string Sha256 = "";
    [DataMember(Name = "notes")] public string? Notes;
    public Version Version = new(0, 0);
}

/// The signed package, used the same way by the updater and by the setup program:
/// signature first, then size and hash, and only then is a file unpacked.
internal static partial class Package
{
    public const string ZipName = "KittyTaskbar.zip", JsonName = "update.json", SigName = "update.json.sig", Exe = "KittyTaskbar.exe";
    const long MaxZip = 400L << 20, MaxUnpacked = 1000L << 20;

    public static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static Manifest Read(byte[] json, byte[] sigText, string keyX, string keyY)
    {
        try
        {
            if (keyX.Length == 0) throw new CryptographicException("no release key in this build");
            var sig = Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(sigText).Trim());
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = Convert.FromBase64String(keyX), Y = Convert.FromBase64String(keyY) } });
            if (!key.VerifyData(json, sig, HashAlgorithmName.SHA256)) throw new CryptographicException("signature does not match");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { throw new PackageException(Trouble.BadSignature, ex.Message, ex); }
        try
        {
            var m = (Manifest)new DataContractJsonSerializer(typeof(Manifest)).ReadObject(new MemoryStream(json))!;
            if (!Regex.IsMatch(m.VersionText, @"^\d{1,4}\.\d{1,4}\.\d{1,4}$") || !Regex.IsMatch(m.Sha256 ?? "", "^[0-9a-fA-F]{64}$") || m.Size <= 0 || m.Size > MaxZip) throw new FormatException("a field is not valid");
            m.Version = Version.Parse(m.VersionText);
            return m;
        }
        catch (Exception ex) when (ex is not PackageException) { throw new PackageException(Trouble.BadFile, "update.json: " + ex.Message, ex); }
    }

    public static void CheckZip(Stream zip, Manifest m)
    {
        if (zip.Length != m.Size) throw new PackageException(Trouble.BadFile, "size " + zip.Length + " instead of " + m.Size);
        zip.Position = 0;
        using var sha = SHA256.Create();
        var hash = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "");
        zip.Position = 0;
        if (!string.Equals(hash, m.Sha256, StringComparison.OrdinalIgnoreCase)) throw new PackageException(Trouble.BadFile, "hash does not match");
    }

    /// unpacks into a new folder; no entry may lead out of it
    public static void Unpack(Stream zip, string dir, Action<double>? progress = null)
    {
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        try
        {
            using var z = new ZipArchive(zip, ZipArchiveMode.Read, true);
            long total = 0, done = 0;
            foreach (var e in z.Entries) total += e.Length;
            if (total > MaxUnpacked || z.Entries.Count > 5000) throw new PackageException(Trouble.BadFile, "package is too large");
            var buffer = new byte[1 << 17];
            foreach (var e in z.Entries)
            {
                var name = e.FullName.Replace('/', '\\');
                if (name.EndsWith("\\")) continue;
                var parts = name.Split('\\');
                if (name.Contains(":") || parts.Any(p => p.Length == 0 || p.Trim('.', ' ').Length == 0)) throw new PackageException(Trouble.BadFile, "bad name in package");
                var path = Path.GetFullPath(Path.Combine(root, name));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new PackageException(Trouble.BadFile, "bad name in package");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var from = e.Open();
                using var to = new FileStream(path, FileMode.CreateNew);
                long left = e.Length;
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    left -= n; done += n;
                    if (left < 0) throw new PackageException(Trouble.BadFile, "wrong length in package");
                    to.Write(buffer, 0, n);
                    progress?.Invoke(total > 0 ? (double)done / total : 1);
                }
            }
            if (!File.Exists(Path.Combine(dir, Exe))) throw new PackageException(Trouble.BadFile, "no program in the package");
        }
        catch (Exception ex)
        {
            try { Directory.Delete(dir, true); } catch { }
            if (ex is PackageException) throw;
            if (ex is InvalidDataException) throw new PackageException(Trouble.BadFile, ex.Message, ex);
            throw new PackageException(Trouble.Disk, ex.Message, ex);
        }
    }
}
