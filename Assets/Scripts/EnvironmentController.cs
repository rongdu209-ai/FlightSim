using UnityEngine;

/// <summary>
/// Time of day and weather: sun, ambient light, sky colour, fog (visibility) and an overcast cloud deck.
/// The sky is drawn as a flat colour matched to the fog so the horizon blends cleanly.
/// </summary>
public class EnvironmentController : MonoBehaviour
{
    public static readonly string[] TimeNames = { "DAY", "DUSK", "NIGHT" };
    public static readonly string[] WeatherNames = { "CLEAR", "HAZE", "OVERCAST" };

    public Camera cam;
    public float islandSize = 16000f;
    [Tooltip("Height of the overcast cloud layer (metres).")]
    public float cloudBase = 2800f;

    Light sun;
    GameObject cloudDeck;
    Material cloudMaterial;

    /// <param name="time">Index into TimeNames.</param>
    /// <param name="weather">Index into WeatherNames.</param>
    public void Apply(int time, int weather)
    {
        if (sun == null)
        {
            GameObject lightObject = GameObject.Find("Directional Light");
            if (lightObject != null) sun = lightObject.GetComponent<Light>();
        }

        Color sky, sunColor, ambient;
        float sunIntensity;
        Vector3 sunAngles;
        switch (time)
        {
            case 1: // dusk: low orange sun
                sky = new Color(0.85f, 0.55f, 0.4f);
                sunColor = new Color(1f, 0.6f, 0.35f);
                ambient = new Color(0.35f, 0.3f, 0.32f);
                sunIntensity = 0.8f;
                sunAngles = new Vector3(8f, -100f, 0f);
                break;
            case 2: // night: faint bluish moonlight
                sky = new Color(0.02f, 0.03f, 0.07f);
                sunColor = new Color(0.55f, 0.65f, 1f);
                ambient = new Color(0.06f, 0.07f, 0.11f);
                sunIntensity = 0.18f;
                sunAngles = new Vector3(50f, 40f, 0f);
                break;
            default: // day
                sky = new Color(0.55f, 0.72f, 0.93f);
                sunColor = new Color(1f, 0.97f, 0.9f);
                ambient = new Color(0.5f, 0.54f, 0.6f);
                sunIntensity = 1.1f;
                sunAngles = new Vector3(45f, -30f, 0f);
                break;
        }

        float visibility = islandSize * 1.2f;
        bool overcast = false;
        if (weather == 1) // haze: the same sky, much less visibility
        {
            visibility = islandSize * 0.4f;
            sky = Color.Lerp(sky, new Color(0.75f, 0.76f, 0.76f) * Brightness(sky), 0.5f);
        }
        else if (weather == 2) // overcast: grey, dim, no direct sun to speak of
        {
            overcast = true;
            visibility = islandSize * 0.6f;
            float level = Brightness(sky);
            sky = new Color(0.62f, 0.64f, 0.67f) * Mathf.Max(level, 0.06f);
            sky.a = 1f;
            sunIntensity *= 0.35f;
            ambient *= 0.9f;
        }
        sky.a = 1f;

        if (sun != null)
        {
            sun.color = sunColor;
            sun.intensity = sunIntensity;
            sun.transform.rotation = Quaternion.Euler(sunAngles);
        }

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = ambient;
        // Dim the skybox reflections on shiny surfaces (sea, canopy) to match the time of day.
        RenderSettings.reflectionIntensity = Mathf.Clamp01(Brightness(sky) / 0.69f);

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = sky;
        RenderSettings.fogStartDistance = visibility * 0.1f;
        RenderSettings.fogEndDistance = visibility;

        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = sky;
        }

        SetCloudDeck(overcast, sky);
    }

    // Rough perceived brightness, 0..1.
    static float Brightness(Color c)
    {
        return Mathf.Clamp01(0.3f * c.r + 0.6f * c.g + 0.1f * c.b);
    }

    /// <summary>A flat cloud layer: one sheet seen from below and one from above.</summary>
    void SetCloudDeck(bool visible, Color color)
    {
        if (!visible)
        {
            if (cloudDeck != null) cloudDeck.SetActive(false);
            return;
        }

        if (cloudDeck == null)
        {
            cloudMaterial = FlightMaterials.CreateUnlit(color);
            cloudDeck = new GameObject("Cloud Deck");
            float scale = islandSize * 6f / 10f; // the Plane primitive is 10 x 10 units
            for (int side = 0; side < 2; side++)
            {
                GameObject sheet = GameObject.CreatePrimitive(PrimitiveType.Plane);
                DestroyImmediate(sheet.GetComponent<Collider>());
                sheet.transform.SetParent(cloudDeck.transform, false);
                sheet.transform.localPosition = new Vector3(0f, side == 0 ? 0f : 0.5f, 0f);
                // A plane is only visible from its front: flip the first sheet to face down.
                sheet.transform.localEulerAngles = new Vector3(side == 0 ? 180f : 0f, 0f, 0f);
                sheet.transform.localScale = new Vector3(scale, 1f, scale);
                Renderer sheetRenderer = sheet.GetComponent<Renderer>();
                sheetRenderer.sharedMaterial = cloudMaterial;
                sheetRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                sheetRenderer.receiveShadows = false;
            }
        }

        cloudDeck.transform.position = new Vector3(0f, cloudBase, 0f);
        // Slightly brighter than the fog so the layer reads as cloud.
        cloudMaterial.color = Color.Lerp(color, Color.white, 0.15f);
        cloudDeck.SetActive(true);
    }
}
