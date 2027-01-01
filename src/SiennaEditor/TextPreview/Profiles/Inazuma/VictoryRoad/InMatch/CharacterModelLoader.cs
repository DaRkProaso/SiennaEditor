using System.Numerics;
using BCnEncoder.Decoder;
using CFGBINManager;
using SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle;
using VictoryTool.G4.Animations;
using VictoryTool.G4.Textures;

namespace SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.InMatch;

/// <summary>Finds and reads the 3D model that the game assigns to a character.</summary>
internal sealed class CharacterModelLoader(PreviewDumpSettings settings)
{
    private const string TableDirectory = "data/common/gamedata/character";
    private const string ModelRoot = "data/common/chr/";
    private const string TextureRoot = "data/dx11/chr/";
    private static readonly string[] Tables = ["chara_base_", "chara_model_", "chara_parts_"];
    private static readonly char[] Digits = [.. "0123456789"];
    private static readonly string[] Builds = ["c000101", "c000201", "c000301", "c000401"];

    // "UIポーズ1L", requested by active_talk_window.lua for the dialogue windows of a match.
    private const uint Pose = 0xbe572edf;
    private readonly PreviewDump dump = new(settings);
    private readonly Lock gate = new();
    private Catalog? catalog;

    private sealed record ModelInfo(uint Body, uint Clothes, string Head, uint Skin, bool OpenCollar);
    private sealed record BodyInfo(string Definition, string Skin, int Type, int Build, int Size);
    private sealed record ClothesInfo(string? Model, string? Texture, int Shape, bool ReplacesSkin);
    private sealed record Catalog(Dictionary<uint, uint> Characters, Dictionary<uint, ModelInfo> Models,
        Dictionary<uint, BodyInfo> Bodies, Dictionary<uint, (int Start, int Count)> ClothesRanges, List<ClothesInfo> Clothes);

    internal async Task<CharacterModel?> Load(uint character, CancellationToken token)
    {
        var tables = ReadCatalog(token);
        if (tables is null || !tables.Characters.TryGetValue(character, out uint modelId) ||
            !tables.Models.TryGetValue(modelId, out var info) || !tables.Bodies.TryGetValue(info.Body, out var body))
            return null;

        ClothesInfo? clothes = null;
        string? clothesTexture = null;
        if (tables.ClothesRanges.TryGetValue(info.Clothes, out var range) && range.Start >= 0 && range.Count > 0 &&
            range.Start + range.Count <= tables.Clothes.Count)
        {
            var options = tables.Clothes.GetRange(range.Start, range.Count);
            clothes = options.FirstOrDefault(option => option.Shape == body.Type) ??
                options.FirstOrDefault(option => option.Shape == body.Size) ?? options[0];
            // Body shapes share the texture named by the first row.
            clothesTexture = clothes.Texture ?? options[0].Texture;
        }

        var sources = new List<(string Model, string? Texture, Vector3? Skin, bool IsHead)>
        {
            (info.Head, Path.ChangeExtension(info.Head, ".g4tx"), null, true)
        };
        if (clothes?.Model is { } clothesModel && clothesTexture is not null)
            sources.Add((clothesModel, clothesTexture, null, false));
        if (clothes?.ReplacesSkin != true)
        {
            var skin = new Vector3(info.Skin >> 24, info.Skin >> 16 & 255, info.Skin >> 8 & 255) / 255;
            sources.Add((body.Skin, null, skin, false));
        }

        // Most characters share one of four skeletons; the rest name their own in the body definition.
        string build = Builds[body.Build % Builds.Length];
        string skeletonPath = $"{ModelRoot}{build}/{build}.g4sk";
        string animationsPath = $"{ModelRoot}{build}/{build}_p010.g4pk";
        if (!body.Definition.StartsWith("_common/", StringComparison.Ordinal) &&
            dump.ReadAvailable(new HashSet<string> { ModelRoot + body.Definition }, token).Values.FirstOrDefault() is { } definition &&
            BinCodec.Read(definition, VictoryRoadNames.Structures).FindRows("SETUP_PARAM")
                .FirstOrDefault(row => row.Values.Count > 1 && Text(row, 0) == "Skeleton") is { } skeletonRow &&
            Text(skeletonRow, 1) is { } ownSkeleton)
            skeletonPath = "data/" + ownSkeleton;
        var paths = new HashSet<string>(StringComparer.Ordinal) { skeletonPath, animationsPath };
        foreach (var source in sources)
        {
            paths.Add(ModelRoot + source.Model);
            paths.Add(ModelRoot + Path.ChangeExtension(source.Model, ".g4mg"));
            if (source.Texture is not null) paths.Add(TextureRoot + source.Texture);
        }
        var files = dump.ReadAvailable(paths, token);
        if (!files.TryGetValue(skeletonPath, out var skeleton) || !files.TryGetValue(animationsPath, out var animations) ||
            CharacterPose.Read(skeleton, animations, Pose) is not { } pose)
            return null;

        var decoder = new BcDecoder();
        var parts = new List<CharacterPart>();
        foreach (var source in sources)
        {
            if (!files.TryGetValue(ModelRoot + source.Model, out var model) ||
                !files.TryGetValue(ModelRoot + Path.ChangeExtension(source.Model, ".g4mg"), out var geometry))
            {
                if (source.Model == info.Head) return null;
                continue;
            }

            var textures = files.TryGetValue(TextureRoot + source.Texture, out var textureData)
                ? G4TxDocument.Read(textureData.AsSpan()).Textures : [];
            var decoded = new Dictionary<G4TextureEntry, CharacterTexture>();
            foreach (var mesh in CharacterMeshReader.Read(model, geometry))
            {
                token.ThrowIfCancellationRequested();
                // Uniforms have the folded and the raised collar; each character wears one.
                if (mesh.Name == (info.OpenCollar ? "collar_10" : "collar_11")) continue;
                parts.Add(new(pose.Apply(mesh, source.IsHead ? "c_head_1_0" : "c_c_1_1"), new(await Texture(""), await Texture("oc"), await Texture("sp"), await Texture("spm")),
                    source.Skin));

                async Task<CharacterTexture?> Texture(string kind)
                {
                    if (FindTexture(textures, mesh, kind) is not { } entry) return null;
                    if (decoded.TryGetValue(entry, out var texture)) return texture;
                    var pixels = await ChronicleAssets.DecodeDds(decoder, entry, token);
                    decoded.Add(entry, texture = new(pixels.Width, pixels.Height, pixels.BgraPixels));
                    return texture;
                }
            }
        }
        return new(parts, body.Type);
    }

    /// <summary>The color texture is "name_20" and the others add their kind, as in "name_20oc".</summary>
    private static G4TextureEntry? FindTexture(IReadOnlyList<G4TextureEntry> textures, CharacterMesh mesh, string kind)
    {
        var listed = textures.Where(texture => mesh.Textures.Contains(CharacterPose.Key(texture.Name))).ToList();
        if (listed.Count > 0)
            return listed.FirstOrDefault(texture => texture.Name[(texture.Name.LastIndexOf('_') + 1)..].TrimStart(Digits) == kind);

        // Without a listed texture, material "name_20M" takes the one with its number.
        string material = mesh.Material;
        string name = (material.EndsWith('M') ? material[..^1] : material) + kind;
        string suffix = name.LastIndexOf('_') is >= 0 and var at ? name[at..] : name;
        return textures.FirstOrDefault(texture => texture.Name == name) ??
            textures.FirstOrDefault(texture => texture.Name.EndsWith(suffix, StringComparison.Ordinal));
    }

    private Catalog? ReadCatalog(CancellationToken token)
    {
        lock (gate)
        {
            if (catalog is not null) return catalog;
            var files = dump.ReadMatchingResources([TableDirectory],
                path => Tables.Any(prefix => VictoryRoadNames.FileVersion(path, TableDirectory, prefix) is not null),
                paths => Tables.All(prefix => paths.Any(path => VictoryRoadNames.FileVersion(path, TableDirectory, prefix) is not null)),
                token);
            if (Latest("chara_base_") is not { } characters || Latest("chara_model_") is not { } models ||
                Latest("chara_parts_") is not { } parts) return null;

            var ids = new Dictionary<uint, uint>();
            foreach (var row in characters.FindRows("CHARA_BASE_INFO"))
                if (row.Values.Count >= 7) ids.TryAdd(Id(row, 0), Id(row, 6));

            var modelRows = new Dictionary<uint, ModelInfo>();
            foreach (var row in models.FindRows("CHARA_MODEL_INFO"))
                if (row.Values.Count >= 17 && Text(row, 10) is { } head)
                    modelRows.TryAdd(Id(row, 0), new(Id(row, 4), Id(row, 5), head, Id(row, 16), Id(row, 12) != 0));

            var bodies = new Dictionary<uint, BodyInfo>();
            foreach (var row in models.FindRows("CHARA_BODY_INFO"))
            {
                if (row.Values.Count < 7 || Text(row, 1) is not { } definition || Text(row, 2) is not { } skin) continue;
                bodies.TryAdd(Id(row, 0), new(definition, skin, (int)Id(row, 4), (int)Id(row, 5), (int)Id(row, 6)));
            }

            var clothes = parts.FindRows("CHARA_PARTS_CLOTHES_INFO").Select(row =>
                new ClothesInfo(Text(row, 0), Text(row, 1), (int)Id(row, 2), Id(row, 16) != 0)).ToList();
            var ranges = new Dictionary<uint, (int, int)>();
            foreach (var (model, reference) in parts.FindRows("CHARA_PARTS_CLOTHES_MODEL")
                .Zip(parts.FindRows("CHARA_PARTS_CLOTHES_MODEL_REF_INFO")))
                ranges.TryAdd(Id(model, 0), ((int)Id(reference, 0), (int)Id(reference, 1)));
            return catalog = new(ids, modelRows, bodies, ranges, clothes);

            CfgDocument? Latest(string prefix) => files
                .Select(file => (Version: VictoryRoadNames.FileVersion(file.Key, TableDirectory, prefix), file.Value))
                .Where(file => file.Version is not null)
                .OrderByDescending(file => file.Version)
                .FirstOrDefault().Value is { } data ? BinCodec.Read(data, VictoryRoadNames.Structures) : null;
        }
    }

    private static uint Id(CfgRow row, int field) =>
        row.Values[field].Kind == ValueKind.String ? 0 : unchecked((uint)row.Values[field].AsInt64());

    private static string? Text(CfgRow row, int field) =>
        row.Values[field] is { Kind: ValueKind.String, Text: { Length: > 0 } text } ? text : null;
}
