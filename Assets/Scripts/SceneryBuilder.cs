using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Things to look at on the ground: the air base (apron, control tower, hangars), forests and towns.
/// Built once at start-up. Buildings have colliders; trees do not.
/// </summary>
public static class SceneryBuilder
{
    public static GameObject Build(float islandSize, Vector3 runwayCenter, float runwayLength, int seed)
    {
        GameObject root = new GameObject("Scenery");
        BuildAirBase(root.transform, runwayCenter, runwayLength);
        BuildForests(root.transform, islandSize, runwayCenter, runwayLength, seed + 10);
        BuildTowns(root.transform, islandSize, runwayCenter, seed + 20);
        return root;
    }

    // ------------------------------------------------------------------ air base

    /// <summary>
    /// West of the runway, near its north end. Everything stays within 250 m of the runway
    /// centreline, where the terrain has been flattened to the runway's elevation.
    /// </summary>
    static void BuildAirBase(Transform parent, Vector3 runway, float runwayLength)
    {
        Material apronMaterial = FlightMaterials.Create(new Color(0.3f, 0.3f, 0.31f), 0.1f);
        Material concrete = FlightMaterials.Create(new Color(0.7f, 0.7f, 0.68f), 0.2f);
        Material hangarMaterial = FlightMaterials.Create(new Color(0.42f, 0.47f, 0.42f), 0.3f);
        Material dark = FlightMaterials.Create(new Color(0.1f, 0.1f, 0.11f), 0.2f);
        Material glass = FlightMaterials.Create(new Color(0.1f, 0.2f, 0.3f), 0.95f);

        float y = runway.y;
        float slab = TerrainBuilder.RunwaySurfaceOffset * 2f; // same thickness as the runway: wheels can roll across
        float apronZ = runway.z + runwayLength * 0.5f - 300f;

        // Apron and the taxiway joining it to the runway.
        Box(parent, "Apron", apronMaterial, new Vector3(runway.x - 130f, y, apronZ), new Vector3(120f, slab, 400f), true);
        Box(parent, "Taxiway", apronMaterial, new Vector3(runway.x - 47.5f, y, apronZ), new Vector3(45f, slab, 30f), true);

        // Control tower: a shaft with a glazed cab on top.
        Vector3 tower = new Vector3(runway.x - 215f, y, apronZ + 150f);
        Box(parent, "Tower", concrete, tower + Vector3.up * 15f, new Vector3(10f, 30f, 10f), true);
        Box(parent, "Tower Cab", glass, tower + Vector3.up * 33f, new Vector3(16f, 6f, 16f), true);

        // Hangars facing the apron, each with a dark door on the apron side.
        for (int i = 0; i < 3; i++)
        {
            Vector3 hangar = new Vector3(runway.x - 215f, y + 7f, apronZ - 160f + i * 65f);
            Box(parent, "Hangar", hangarMaterial, hangar, new Vector3(30f, 14f, 50f), true);
            Box(parent, "Hangar Door", dark, hangar + new Vector3(15.1f, -1f, 0f), new Vector3(0.3f, 12f, 40f), false);
        }
    }

    static GameObject Box(Transform parent, string name, Material material, Vector3 center, Vector3 size, bool keepCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        if (!keepCollider) Object.DestroyImmediate(box.GetComponent<Collider>());
        box.transform.SetParent(parent, false);
        box.transform.position = center;
        box.transform.localScale = size;
        box.GetComponent<Renderer>().sharedMaterial = material;
        return box;
    }

    // ------------------------------------------------------------------ forests

    /// <summary>
    /// Thousands of simple cone trees, merged into two meshes (two shades of green)
    /// so they cost two draw calls rather than thousands of objects.
    /// </summary>
    static void BuildForests(Transform parent, float islandSize, Vector3 runway, float runwayLength, int seed)
    {
        const int Attempts = 9000;
        System.Random rng = new System.Random(seed);

        List<Vector3>[] vertices = { new List<Vector3>(), new List<Vector3>() };
        List<int>[] triangles = { new List<int>(), new List<int>() };

        for (int i = 0; i < Attempts; i++)
        {
            float x = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.94f;
            float z = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.94f;
            float width = Mathf.Lerp(4f, 7f, (float)rng.NextDouble());
            float height = Mathf.Lerp(12f, 22f, (float)rng.NextDouble());
            int shade = rng.Next(2);

            // Above the beach, below the rock line, and clear of the air base.
            float ground = TerrainBuilder.SurfaceHeightAt(x, z);
            if (ground < 6f || ground > 300f) continue;
            float dx = x - runway.x;
            float dz = Mathf.Max(0f, Mathf.Abs(z - runway.z) - runwayLength * 0.5f);
            if (dx * dx + dz * dz < 330f * 330f) continue;

            // A four-sided pyramid, base sunk a little into the ground.
            List<Vector3> v = vertices[shade];
            List<int> t = triangles[shade];
            int first = v.Count;
            float baseY = ground - 1.5f;
            v.Add(new Vector3(x - width, baseY, z - width));
            v.Add(new Vector3(x + width, baseY, z - width));
            v.Add(new Vector3(x + width, baseY, z + width));
            v.Add(new Vector3(x - width, baseY, z + width));
            v.Add(new Vector3(x, ground + height, z));
            for (int side = 0; side < 4; side++)
            {
                // Clockwise seen from outside: corner, apex, next corner.
                t.Add(first + side);
                t.Add(first + 4);
                t.Add(first + (side + 1) % 4);
            }
        }

        Color[] greens = { new Color(0.13f, 0.33f, 0.14f), new Color(0.2f, 0.42f, 0.17f) };
        for (int shade = 0; shade < 2; shade++)
        {
            if (vertices[shade].Count == 0) continue;

            Mesh mesh = new Mesh();
            mesh.name = "Forest " + shade;
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices[shade]);
            mesh.SetTriangles(triangles[shade], 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject forest = new GameObject("Forest " + shade);
            forest.transform.SetParent(parent, false);
            forest.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer meshRenderer = forest.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = FlightMaterials.Create(greens[shade], 0.05f);
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    // ------------------------------------------------------------------ towns

    /// <summary>Two small towns on low, fairly level ground away from the air base.</summary>
    static void BuildTowns(Transform parent, float islandSize, Vector3 runway, int seed)
    {
        System.Random rng = new System.Random(seed);
        Material[] walls =
        {
            FlightMaterials.Create(new Color(0.78f, 0.76f, 0.7f), 0.1f),
            FlightMaterials.Create(new Color(0.62f, 0.58f, 0.52f), 0.1f),
            FlightMaterials.Create(new Color(0.58f, 0.36f, 0.28f), 0.1f),
        };

        int towns = 0;
        for (int attempt = 0; attempt < 2000 && towns < 2; attempt++)
        {
            float cx = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float cz = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float ground = TerrainBuilder.HeightAt(cx, cz);
            if (ground < 10f || ground > 120f) continue;
            if (new Vector2(cx - runway.x, cz - runway.z).magnitude < 2500f) continue;
            // Reject slopes: compare with the ground 100 m away in two directions.
            if (Mathf.Abs(TerrainBuilder.HeightAt(cx + 100f, cz) - ground) > 15f) continue;
            if (Mathf.Abs(TerrainBuilder.HeightAt(cx, cz + 100f) - ground) > 15f) continue;

            GameObject town = new GameObject("Town " + (towns + 1));
            town.transform.SetParent(parent, false);

            // A 5 x 5 street grid with some empty lots.
            for (int gx = -2; gx <= 2; gx++)
            {
                for (int gz = -2; gz <= 2; gz++)
                {
                    float width = Mathf.Lerp(14f, 24f, (float)rng.NextDouble());
                    float depth = Mathf.Lerp(14f, 24f, (float)rng.NextDouble());
                    float height = Mathf.Lerp(8f, 28f, (float)rng.NextDouble());
                    int wall = rng.Next(walls.Length);
                    if (rng.NextDouble() < 0.3) continue;

                    float x = cx + gx * 45f;
                    float z = cz + gz * 45f;
                    float y = TerrainBuilder.SurfaceHeightAt(x, z);
                    if (y < 4f) continue;
                    // Sunk 3 m so nothing floats on uneven ground.
                    Box(town.transform, "Building", walls[wall],
                        new Vector3(x, y + height * 0.5f - 3f, z), new Vector3(width, height, depth), true);
                }
            }
            towns++;
        }
    }
}
