using System.Text;

namespace ReleaseArtifactAttest.Tests;

/// <summary>
/// Seeded property tests over random trees: <c>create</c>, manifest save/load and <c>verify</c> must agree for every
/// seed. A failing case names its seed in the test arguments; rebuild the same tree with <c>new Random(seed)</c>.
/// </summary>
public class CreateVerifyPropertyTests
{
    private const int SeedCount = 60;

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, SeedCount).Select(seed => new object[] { seed });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P1_FreshTree_VerifiesWithoutDifferences(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);

        var result = subject.Verify();

        Assert.Equal(SignatureStatus.Valid, result.Signature);
        Assert.True(result.Files.IsEmpty);
        Assert.True(result.Success);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P2_FlippedByte_IsReportedAsModified(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = subject.Tree.PickNonEmptyFile(subject.Rng);
        var bytes = File.ReadAllBytes(RandomTree.FullPath(dir, path));
        bytes[subject.Rng.Next(bytes.Length)] ^= (byte)(1 + subject.Rng.Next(255));
        File.WriteAllBytes(RandomTree.FullPath(dir, path), bytes);

        AssertDiff(subject.Verify().Files, added: [], removed: [], modified: [path]);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P3_AppendedByte_IsReportedAsModified(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = subject.Tree.PickFile(subject.Rng);
        var bytes = File.ReadAllBytes(RandomTree.FullPath(dir, path));
        File.WriteAllBytes(RandomTree.FullPath(dir, path), [.. bytes, (byte)subject.Rng.Next(256)]);

        AssertDiff(subject.Verify().Files, added: [], removed: [], modified: [path]);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P4_TruncatedByOneByte_IsReportedAsModified(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = subject.Tree.PickNonEmptyFile(subject.Rng);
        var bytes = File.ReadAllBytes(RandomTree.FullPath(dir, path));
        File.WriteAllBytes(RandomTree.FullPath(dir, path), bytes[..^1]);

        AssertDiff(subject.Verify().Files, added: [], removed: [], modified: [path]);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P5_DeletedFile_IsReportedAsRemoved(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = subject.Tree.PickFile(subject.Rng);
        subject.Tree.Delete(path);

        AssertDiff(subject.Verify().Files, added: [], removed: [path], modified: []);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P6_AddedFile_IsReportedAsAdded(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = subject.Tree.AddFile(subject.Rng);

        AssertDiff(subject.Verify().Files, added: [path], removed: [], modified: []);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P7_RenamedFile_IsReportedAsRemovedAndAdded(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var from = subject.Tree.PickFile(subject.Rng);
        var to = subject.Tree.Rename(from, subject.Rng);

        AssertDiff(subject.Verify().Files, added: [to], removed: [from], modified: []);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P8_SwappedContents_ReportsBothFilesAsModified(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);
        if (subject.Tree.Files.Count < 2)
        {
            // Add the file before the manifest is re-created, so it is part of the signed state.
            subject.Tree.AddFile(subject.Rng);
            subject = subject.Recreated();
        }

        var (first, second) = subject.Tree.PickFilesWithDifferentContent(subject.Rng);
        var firstBytes = File.ReadAllBytes(RandomTree.FullPath(dir, first));
        var secondBytes = File.ReadAllBytes(RandomTree.FullPath(dir, second));
        File.WriteAllBytes(RandomTree.FullPath(dir, first), secondBytes);
        File.WriteAllBytes(RandomTree.FullPath(dir, second), firstBytes);

        AssertDiff(subject.Verify().Files, added: [], removed: [], modified: new[] { first, second }.Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P9_ManifestSaveLoad_RoundTripsByteForByte(int seed)
    {
        using var dir = new TempDir();
        using var outDir = new TempDir();
        var subject = Subject.Create(dir, seed);
        var path = Path.Combine(outDir.Path, "release.attest.json");

        ManifestSerializer.Save(subject.Manifest, path);
        var reloaded = ManifestSerializer.Load(path);

        var original = Encoding.UTF8.GetBytes(ManifestSerializer.Serialize(subject.Manifest));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(original, Encoding.UTF8.GetBytes(ManifestSerializer.Serialize(reloaded)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void P10_RecreateFromUnchangedTree_IsByteIdentical(int seed)
    {
        using var dir = new TempDir();
        var subject = Subject.Create(dir, seed);

        var again = subject.Recreated().Manifest;

        if (subject.Algorithm == SignatureAlgorithms.EcdsaP256)
        {
            // ECDSA signatures are randomised, so only the unsigned content is compared.
            Assert.Equal(
                ManifestSerializer.Serialize(subject.Manifest with { Signature = null }),
                ManifestSerializer.Serialize(again with { Signature = null }));
            Assert.Equal(SignatureStatus.Valid, subject.Verifier.CheckSignature(again));
        }
        else
        {
            Assert.Equal(ManifestSerializer.Serialize(subject.Manifest), ManifestSerializer.Serialize(again));
        }
    }

    private static void AssertDiff(FileDiff diff, string[] added, string[] removed, string[] modified)
    {
        Assert.Equal(added, diff.Added);
        Assert.Equal(removed, diff.Removed);
        Assert.Equal(modified, diff.Modified);
        Assert.Empty(diff.CaseRenamed);
    }

    /// <summary>
    /// A random tree, its manifest, the signer that made it and a verifier for the matching public key.
    /// </summary>
    private sealed class Subject
    {
        private readonly TempDir _dir;
        private readonly ISigner _signer;

        private Subject(TempDir dir, RandomTree tree, Random rng, string algorithm, ISigner signer, ReleaseManifest manifest, Verifier verifier)
        {
            _dir = dir;
            Tree = tree;
            Rng = rng;
            Algorithm = algorithm;
            _signer = signer;
            Manifest = manifest;
            Verifier = verifier;
        }

        public RandomTree Tree { get; }

        public Random Rng { get; }

        public string Algorithm { get; }

        public ReleaseManifest Manifest { get; }

        public Verifier Verifier { get; }

        public static Subject Create(TempDir dir, int seed)
        {
            var rng = new Random(seed);
            var tree = RandomTree.Build(dir, rng);
            // Alternate the algorithm by seed so both signature schemes run through every property.
            var algorithm = seed % 2 == 0 ? SignatureAlgorithms.EcdsaP256 : SignatureAlgorithms.Ed25519;
            var pair = KeyFiles.Generate(algorithm);
            var signer = KeyFiles.LoadSigner(pair.PrivateKeyPem);
            var verifier = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem));
            var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, signer);
            return new Subject(dir, tree, rng, algorithm, signer, manifest, verifier);
        }

        /// <summary>
        /// Returns this tree with a manifest re-created from the files as they are now.
        /// </summary>
        public Subject Recreated() =>
            new(_dir, Tree, Rng, Algorithm, _signer, Fixtures.Builder().Create(new CreateOptions { PublishDirectory = _dir.Path }, _signer), Verifier);

        public VerificationResult Verify() => Verifier.Verify(Manifest, _dir.Path);
    }
}

/// <summary>
/// Builds a random publish tree: 1-40 files at depth 0-5, names from an alphabet with spaces, dots, dashes,
/// non-ASCII letters and mixed case, and contents of 0-70,000 bytes. Paths never differ only by case and never
/// clash with a directory, so the tree is valid on case-insensitive file systems.
/// </summary>
internal sealed class RandomTree
{
    private const string NameAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .-éßя日";
    private const int MaxFiles = 40;
    private const int MaxDepth = 5;
    private const int MaxContentLength = 70_000;
    private static readonly int[] ContentBoundaries = [0, 1, 81919, 81920, 81921];

    private readonly TempDir _dir;
    private readonly List<string> _files = [];
    private readonly HashSet<string> _foldedFiles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _foldedDirectories = new(StringComparer.Ordinal);

    private RandomTree(TempDir dir)
    {
        _dir = dir;
    }

    /// <summary>
    /// Relative paths of the files that currently exist, with forward slashes, in creation order.
    /// </summary>
    public IReadOnlyList<string> Files => _files;

    public static RandomTree Build(TempDir dir, Random rng)
    {
        var tree = new RandomTree(dir);
        var count = rng.Next(1, MaxFiles + 1);
        var lengths = Enumerable.Range(0, count).Select(_ => ContentLength(rng)).ToArray();
        if (lengths.All(length => length == 0))
        {
            // Bit flips and truncation need at least one non-empty file.
            lengths[0] = 1;
        }

        foreach (var length in lengths)
        {
            tree.Write(tree.NewPath(rng, directory: null), RandomContent(rng, length));
        }

        return tree;
    }

    public static string FullPath(TempDir dir, string relative) =>
        Path.Combine(dir.Path, relative.Replace('/', Path.DirectorySeparatorChar));

    public string PickFile(Random rng) => _files[rng.Next(_files.Count)];

    public string PickNonEmptyFile(Random rng)
    {
        var nonEmpty = _files.Where(f => new FileInfo(FullPath(_dir, f)).Length > 0).ToList();
        return nonEmpty[rng.Next(nonEmpty.Count)];
    }

    /// <summary>
    /// Picks two distinct files whose contents differ. The caller must ensure the tree has at least two files.
    /// </summary>
    public (string First, string Second) PickFilesWithDifferentContent(Random rng)
    {
        var contents = _files.ToDictionary(f => f, f => File.ReadAllBytes(FullPath(_dir, f)), StringComparer.Ordinal);
        var pairs = (from a in _files
                     from b in _files
                     where string.CompareOrdinal(a, b) < 0 && !contents[a].AsSpan().SequenceEqual(contents[b])
                     select (First: a, Second: b)).ToList();
        if (pairs.Count == 0)
        {
            throw new InvalidOperationException("The random tree has no two files with different contents.");
        }

        return pairs[rng.Next(pairs.Count)];
    }

    /// <summary>
    /// Creates a new file in a random directory and returns its relative path.
    /// </summary>
    public string AddFile(Random rng)
    {
        var path = NewPath(rng, directory: null);
        Write(path, RandomContent(rng, ContentLength(rng)));
        return path;
    }

    public void Delete(string relative)
    {
        File.Delete(FullPath(_dir, relative));
        _files.Remove(relative);
    }

    /// <summary>
    /// Moves a file to a new name in the same directory and returns the new relative path. The new name differs from
    /// the old one ignoring case, so the move is valid on case-insensitive file systems too.
    /// </summary>
    public string Rename(string relative, Random rng)
    {
        var slash = relative.LastIndexOf('/');
        var directory = slash < 0 ? string.Empty : relative[..slash];
        var to = NewPath(rng, directory);
        File.Move(FullPath(_dir, relative), FullPath(_dir, to));
        Reserve(to);
        _files[_files.IndexOf(relative)] = to;
        return to;
    }

    /// <summary>
    /// Returns a path that is free in this tree (ignoring case) under <paramref name="directory"/>. When null, an
    /// existing file's directory is used half of the time and a fresh random one at depth 0-5 otherwise.
    /// </summary>
    private string NewPath(Random rng, string? directory)
    {
        for (var attempt = 0; attempt < 10_000; attempt++)
        {
            var parent = directory ?? RandomDirectory(rng);
            var name = RandomName(rng);
            var path = parent.Length == 0 ? name : $"{parent}/{name}";
            if (IsFree(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException("Could not find a free path in the random tree.");
    }

    private static int ContentLength(Random rng) =>
        rng.Next(6) == 0 ? ContentBoundaries[rng.Next(ContentBoundaries.Length)] : rng.Next(0, MaxContentLength + 1);

    private static byte[] RandomContent(Random rng, int length)
    {
        var content = new byte[length];
        rng.NextBytes(content);
        return content;
    }

    private static string RandomName(Random rng)
    {
        while (true)
        {
            var chars = new char[rng.Next(1, 9)];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = NameAlphabet[rng.Next(NameAlphabet.Length)];
            }

            var name = new string(chars);
            if (rng.Next(5) == 0)
            {
                name = "." + name;
            }

            // Windows rejects trailing dots and spaces, and "." and ".." are not names.
            if (name.EndsWith('.') || name.EndsWith(' ') || name.Trim('.', ' ').Length == 0)
            {
                continue;
            }

            return name;
        }
    }

    private string RandomDirectory(Random rng)
    {
        if (_files.Count > 0 && rng.Next(2) == 0)
        {
            var existing = _files[rng.Next(_files.Count)];
            var slash = existing.LastIndexOf('/');
            return slash < 0 ? string.Empty : existing[..slash];
        }

        var depth = rng.Next(0, MaxDepth + 1);
        var segments = new string[depth];
        for (var i = 0; i < depth; i++)
        {
            segments[i] = RandomName(rng);
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// A path is free when its folded form is neither a file nor a directory and no ancestor is a file. Names are never
    /// released, so a deleted or renamed name stays reserved in every case.
    /// </summary>
    private bool IsFree(string path)
    {
        var folded = Fold(path);
        if (_foldedFiles.Contains(folded) || _foldedDirectories.Contains(folded))
        {
            return false;
        }

        var parts = folded.Split('/');
        for (var i = 1; i < parts.Length; i++)
        {
            if (_foldedFiles.Contains(string.Join('/', parts[..i])))
            {
                return false;
            }
        }

        return true;
    }

    private void Write(string path, byte[] content)
    {
        var full = FullPath(_dir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        Reserve(path);
        _files.Add(path);
    }

    private void Reserve(string path)
    {
        var folded = Fold(path);
        _foldedFiles.Add(folded);
        var parts = folded.Split('/');
        for (var i = 1; i < parts.Length; i++)
        {
            _foldedDirectories.Add(string.Join('/', parts[..i]));
        }
    }

    private static string Fold(string path) => path.ToLowerInvariant();
}
