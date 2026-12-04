using UnityEngine;

/// <summary>Builds a procedural island (mesh + collider + height-coloured texture), a runway and a sea plane.</summary>
public static class TerrainBuilder
{
    /// <param name="runwayCenter">Centre of the runway; its y is the runway elevation. The runway runs along z.</param>
    /// <param name="runwayLength">Runway length in metres. The terrain around it is flattened to the runway elevation.</param>
    // Parameters of the island that was last built, so HeightAt can be queried afterwards.
    static float islandSize = 1f, islandHeightScale;
    static float noiseOffsetX, noiseOffsetZ;
    static Vector3 flatCenter;
    static float flatLength;
    // Vertex heights of the built mesh, for queries that must match the rendered surface exactly.
    static float[] meshHeights;
    static int meshResolution;

    /// <summary>Terrain height at a world position, from the same formula the mesh was built with.</summary>
    public static float HeightAt(float wx, float wz)
    {
        float u = wx / islandSize + 0.5f;
        float v = wz / islandSize + 0.5f;

        // Fractal noise, faded to below sea level toward the edges so we get an island.
        float noise = Fbm(noiseOffsetX + u * 5f, noiseOffsetZ + v * 5f);
        float fromCenter = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
        // Note: Mathf.SmoothStep(from, to, t) interpolates; it is not GLSL's smoothstep(edge0, edge1, x).
        float falloff = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, fromCenter));
        float height = (noise * falloff - 0.22f) * islandHeightScale;

        // Flatten the ground around the runway, blending back into the natural terrain.
        float dx = wx - flatCenter.x;
        float dz = Mathf.Max(0f, Mathf.Abs(wz - flatCenter.z) - flatLength * 0.5f);
        float toRunway = Mathf.Sqrt(dx * dx + dz * dz);
        return Mathf.Lerp(flatCenter.y, height, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(250f, 1500f, toRunway)));
    }

    /// <summary>Height of the rendered island mesh (linear between vertices), unlike the analytic HeightAt.</summary>
    public static float SurfaceHeightAt(float wx, float wz)
    {
        if (meshHeights == null) return HeightAt(wx, wz);
        int n = meshResolution;
        float fx = Mathf.Clamp((wx / islandSize + 0.5f) * (n - 1), 0f, n - 1.001f);
        float fz = Mathf.Clamp((wz / islandSize + 0.5f) * (n - 1), 0f, n - 1.001f);
        int ix = (int)fx, iz = (int)fz;
        float tx = fx - ix, tz = fz - iz;
        float h00 = meshHeights[iz * n + ix], h10 = meshHeights[iz * n + ix + 1];
        float h01 = meshHeights[(iz + 1) * n + ix], h11 = meshHeights[(iz + 1) * n + ix + 1];
        // Same diagonal split as the triangles built in BuildIsland.
        return tx + tz <= 1f
            ? h00 + (h10 - h00) * tx + (h01 - h00) * tz
            : h11 + (h01 - h11) * (1f - tx) + (h10 - h11) * (1f - tz);
    }

    public static GameObject BuildIsland(float size, float heightScale, int resolution, int seed,
        Vector3 runwayCenter, float runwayLength)
    {
        System.Random rng = new System.Random(seed);
        islandSize = size;
        islandHeightScale = heightScale;
        noiseOffsetX = (float)rng.NextDouble() * 1000f;
        noiseOffsetZ = (float)rng.NextDouble() * 1000f;
        flatCenter = runwayCenter;
        flatLength = runwayLength;

        int n = resolution;
        Vector3[] vertices = new Vector3[n * n];
        Vector2[] uvs = new Vector2[n * n];
        Color[] pixels = new Color[n * n];
        meshHeights = new float[n * n];
        meshResolution = n;

        for (int z = 0; z < n; z++)
        {
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)(n - 1);
                float v = z / (float)(n - 1);

                float wx = (u - 0.5f) * size;
                float wz = (v - 0.5f) * size;
                float height = HeightAt(wx, wz);

                int i = z * n + x;
                vertices[i] = new Vector3(wx, height, wz);
                meshHeights[i] = height;
                uvs[i] = new Vector2(u, v);
                pixels[i] = ColorForHeight(height, heightScale);
            }
        }

        int[] triangles = new int[(n - 1) * (n - 1) * 6];
        int t = 0;
        for (int z = 0; z < n - 1; z++)
        {
            for (int x = 0; x < n - 1; x++)
            {
                int i = z * n + x;
                triangles[t++] = i;
                triangles[t++] = i + n;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = i + n;
                triangles[t++] = i + n + 1;
            }
        }

        Mesh mesh = new Mesh();
        mesh.name = "Island";
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        Texture2D texture = new Texture2D(n, n, TextureFormat.RGB24, true);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.SetPixels(pixels);
        texture.Apply();

        Material material = FlightMaterials.Create(Color.white, 0.05f);
        material.mainTexture = texture;

        GameObject go = new GameObject("Island");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
        return go;
    }

    /// <summary>Runway slab along z. Its top surface sits at center.y + SurfaceOffset.</summary>
    public const float RunwaySurfaceOffset = 0.15f;

    public static GameObject BuildRunway(Vector3 center, float length, float width)
    {
        GameObject runway = GameObject.CreatePrimitive(PrimitiveType.Cube); // keeps its BoxCollider
        runway.name = "Runway";
        runway.transform.position = center;
        runway.transform.localScale = new Vector3(width, RunwaySurfaceOffset * 2f, length);
        runway.GetComponent<Renderer>().sharedMaterial = FlightMaterials.Create(new Color(0.16f, 0.16f, 0.17f), 0.1f);

        Material paint = FlightMaterials.Create(new Color(0.92f, 0.92f, 0.88f), 0.1f);
        float markY = center.y + RunwaySurfaceOffset + 0.03f;

        // Centre-line dashes.
        for (float z = -length * 0.5f + 90f; z <= length * 0.5f - 90f; z += 60f)
            AddMarking(runway.transform, paint, new Vector3(center.x, markY, center.z + z), new Vector3(1f, 0.02f, 30f));

        // Threshold bars at both ends.
        for (int end = -1; end <= 1; end += 2)
        {
            float z = center.z + end * (length * 0.5f - 30f);
            for (float x = -width * 0.5f + 4f; x <= width * 0.5f - 4f; x += 4f)
                AddMarking(runway.transform, paint, new Vector3(center.x + x, markY, z), new Vector3(1.8f, 0.02f, 30f));
        }

        // Edge lights (unlit, so they glow at night) every 100 m down both sides.
        Material lamp = FlightMaterials.CreateUnlit(new Color(1f, 0.95f, 0.75f));
        float lampY = center.y + RunwaySurfaceOffset + 0.5f;
        for (float z = -length * 0.5f; z <= length * 0.5f + 0.5f; z += 100f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 p = new Vector3(center.x + side * (width * 0.5f + 3f), lampY, center.z + z);
                AddMarking(runway.transform, lamp, p, new Vector3(1.2f, 1.2f, 1.2f));
            }
        }
        return runway;
    }

    static void AddMarking(Transform parent, Material material, Vector3 position, Vector3 size)
    {
        GameObject mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mark.name = "Marking";
        Object.DestroyImmediate(mark.GetComponent<Collider>());
        mark.transform.position = position;
        mark.transform.localScale = size;
        mark.GetComponent<Renderer>().sharedMaterial = material;
        mark.transform.SetParent(parent, true);
    }

    public static GameObject BuildSea(float size)
    {
        GameObject sea = GameObject.CreatePrimitive(PrimitiveType.Plane); // 10 x 10 units
        sea.name = "Sea";
        sea.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
        sea.GetComponent<Renderer>().sharedMaterial = FlightMaterials.Create(new Color(0.08f, 0.3f, 0.5f), 0.85f);
        return sea;
    }

    static float Fbm(float x, float y)
    {
        float sum = 0f, amplitude = 0.5f, frequency = 1f, total = 0f;
        for (int o = 0; o < 5; o++)
        {
            sum += Mathf.PerlinNoise(x * frequency, y * frequency) * amplitude;
            total += amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }
        return sum / total;
    }

    static Color ColorForHeight(float h, float heightScale)
    {
        Color sand = new Color(0.76f, 0.70f, 0.50f);
        Color grass = new Color(0.30f, 0.52f, 0.20f);
        Color forest = new Color(0.16f, 0.36f, 0.14f);
        Color rock = new Color(0.45f, 0.42f, 0.40f);
        Color snow = new Color(0.95f, 0.95f, 0.97f);

        float k = h / heightScale;
        if (k < 0.012f) return sand;
        if (k < 0.03f) return Color.Lerp(sand, grass, Mathf.InverseLerp(0.012f, 0.03f, k));
        if (k < 0.18f) return Color.Lerp(grass, forest, Mathf.InverseLerp(0.03f, 0.18f, k));
        if (k < 0.28f) return Color.Lerp(forest, rock, Mathf.InverseLerp(0.18f, 0.28f, k));
        if (k < 0.38f) return Color.Lerp(rock, snow, Mathf.InverseLerp(0.28f, 0.38f, k));
        return snow;
    }
}

/// <summary>Creates a lit material that works in URP, HDRP or the Built-in pipeline.</summary>
public static class FlightMaterials
{
    public static Material Create(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("HDRP/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        Material material = new Material(shader);
        material.color = color;
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    /// <summary>Flat, unshaded colour: tracers, explosions, missile smoke.</summary>
    public static Material CreateUnlit(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("HDRP/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        Material material = new Material(shader);
        material.color = color;
        return material;
    }
}
