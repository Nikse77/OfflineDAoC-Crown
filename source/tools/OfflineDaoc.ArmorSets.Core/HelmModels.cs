using System.IO;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>A triangle mesh of a helm model: positions (x, y, z per vertex), texture coordinates (u, v per vertex) and triangles.</summary>
public sealed record HelmMesh(float[] Positions, float[] TextureCoordinates, int[] Triangles)
{
    public int VertexCount => Positions.Length / 3;
}

/// <summary>
/// Owner 2026-12-14: the helm preview of the studio. A Catacombs helm model id is a row of gamedata's items.csv, whose third column
/// names the NIF in app\items. The helms are Gamebryo 10.1 files without block sizes, so the triangle meshes are found by their
/// own shape: a NiTriShapeData body (vertex count, vertices, vector flags, normals, bound, colours, texture coordinates, triangles)
/// that is consistent from end to end. Models in a newer format give no mesh, and the studio says the preview is not available.
/// </summary>
public static class HelmModels
{
    private const int MaxVertices = 5000;

    /// <summary>The NIF file name of every items.csv row ("1240" → "albHelm02_Bri_m"), from gamedata.mpk.</summary>
    public static IReadOnlyDictionary<int, string> NifNames(GameData data)
    {
        var names = new Dictionary<int, string>();
        MpkEntry? items = data.Archive.Find("items.csv");
        if (items == null) return names;
        foreach (string line in Encoding.Latin1.GetString(items.Data).Split('\n'))
        {
            string[] fields = line.TrimEnd('\r').Split(',');
            if (fields.Length > 2 && int.TryParse(fields[0], out int id) && fields[2].Trim().Length > 0) names[id] = fields[2].Trim();
        }
        return names;
    }

    /// <summary>The triangle meshes of a NIF file; empty when none is found.</summary>
    public static IReadOnlyList<HelmMesh> ReadMeshes(byte[] nif)
    {
        var meshes = new List<HelmMesh>();
        for (int offset = 0; offset + 40 < nif.Length; offset++)
            if (TryMesh(nif, offset, out HelmMesh? mesh, out int end))
            {
                meshes.Add(mesh!);
                offset = end - 1;
            }
        return meshes;
    }

    /// <summary>The meshes as one (indices moved past the earlier vertices); null when there is none.</summary>
    public static HelmMesh? Merge(IReadOnlyList<HelmMesh> meshes)
    {
        if (meshes.Count == 0) return null;
        if (meshes.Count == 1) return meshes[0];
        var positions = new List<float>();
        var uvs = new List<float>();
        var triangles = new List<int>();
        foreach (HelmMesh mesh in meshes)
        {
            int first = positions.Count / 3;
            positions.AddRange(mesh.Positions);
            uvs.AddRange(mesh.TextureCoordinates);
            triangles.AddRange(mesh.Triangles.Select(i => i + first));
        }
        return new HelmMesh(positions.ToArray(), uvs.ToArray(), triangles.ToArray());
    }

    private static bool TryMesh(byte[] b, int offset, out HelmMesh? mesh, out int end)
    {
        mesh = null;
        end = offset;
        int n = b.Length;
        int count = BitConverter.ToUInt16(b, offset);
        if (count < 3 || count > MaxVertices) return false;
        int p = offset + 4; // vertex count, keep flags, compress flags
        if (b[p] != 1) return false; // has vertices
        p++;
        if (p + count * 12 + 2 > n) return false;
        var positions = new float[count * 3];
        for (int i = 0; i < positions.Length; i++)
        {
            float v = BitConverter.ToSingle(b, p + i * 4);
            if (!float.IsFinite(v) || Math.Abs(v) > 1000) return false;
            positions[i] = v;
        }
        p += count * 12;
        int vectorFlags = BitConverter.ToUInt16(b, p);
        p += 2;
        if ((vectorFlags & ~0x103F) != 0) return false;
        if (p >= n || b[p] > 1) return false;
        bool normals = b[p++] == 1;
        if (normals)
        {
            p += count * 12;
            if ((vectorFlags & 0x1000) != 0) p += count * 24; // tangents and bitangents
        }
        if (p + 17 > n) return false;
        p += 16; // bound centre and radius
        if (b[p] > 1) return false;
        bool colours = b[p++] == 1;
        if (colours) p += count * 16;
        int uvSets = vectorFlags & 0x3F;
        if (uvSets < 1 || p + count * 8 * uvSets + 8 > n) return false;
        var uvs = new float[count * 2];
        for (int i = 0; i < uvs.Length; i++)
        {
            float v = BitConverter.ToSingle(b, p + i * 4);
            if (!float.IsFinite(v) || Math.Abs(v) > 20) return false;
            uvs[i] = v;
        }
        p += count * 8 * uvSets;
        p += 2; // consistency flags
        int triangles = BitConverter.ToUInt16(b, p);
        p += 2;
        long points = BitConverter.ToUInt32(b, p);
        p += 4;
        if (triangles < 1 || points != triangles * 3L) return false;
        if (p >= n || b[p] != 1) return false; // has triangles
        p++;
        if (p + triangles * 6 > n) return false;
        var indices = new int[triangles * 3];
        for (int i = 0; i < indices.Length; i++)
        {
            int index = BitConverter.ToUInt16(b, p + i * 2);
            if (index >= count) return false;
            indices[i] = index;
        }
        end = p + triangles * 6;
        mesh = new HelmMesh(positions, uvs, indices);
        return true;
    }
}
