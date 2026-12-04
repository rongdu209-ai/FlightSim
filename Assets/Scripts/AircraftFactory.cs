using System.Collections.Generic;
using UnityEngine;

/// <summary>Builds a twin-tail jet out of primitives. Shared by the player and the enemy aircraft.</summary>
public static class AircraftFactory
{
    /// <summary>Lowest point of the wheels below the aircraft's origin (wheel centre + radius).</summary>
    public const float WheelBottom = 1.95f;

    /// <summary>Adds the visible airframe (no colliders) to <paramref name="root"/>. Forward is +z.</summary>
    public static void BuildVisual(GameObject root, Color bodyColor, Color accentColor)
    {
        Material body = FlightMaterials.Create(bodyColor, 0.5f);
        Material accent = FlightMaterials.Create(accentColor, 0.5f);
        Material glass = FlightMaterials.Create(new Color(0.1f, 0.2f, 0.3f), 0.95f);
        Material dark = FlightMaterials.Create(new Color(0.12f, 0.12f, 0.13f), 0.3f);

        // Fuselage: a capsule laid along the forward (z) axis, 13 m long.
        AddPart(root, PrimitiveType.Capsule, body, new Vector3(0f, 0f, 0f), new Vector3(90f, 0f, 0f), new Vector3(1.4f, 6.5f, 1.4f));
        AddPart(root, PrimitiveType.Sphere, body, new Vector3(0f, -0.05f, 6.2f), Vector3.zero, new Vector3(0.9f, 0.8f, 4f));       // nose
        AddPart(root, PrimitiveType.Sphere, glass, new Vector3(0f, 0.6f, 2.6f), Vector3.zero, new Vector3(0.9f, 0.9f, 3.2f));       // canopy
        AddPart(root, PrimitiveType.Cylinder, dark, new Vector3(0f, 0f, -6.6f), new Vector3(90f, 0f, 0f), new Vector3(1.1f, 0.4f, 1.1f)); // nozzle

        // Swept wings and tailplanes: a positive yaw sweeps the right-hand tip backwards.
        AddPart(root, PrimitiveType.Cube, body, new Vector3(2.9f, 0f, -1.2f), new Vector3(0f, 25f, 0f), new Vector3(5f, 0.14f, 2.8f));
        AddPart(root, PrimitiveType.Cube, body, new Vector3(-2.9f, 0f, -1.2f), new Vector3(0f, -25f, 0f), new Vector3(5f, 0.14f, 2.8f));
        AddPart(root, PrimitiveType.Cube, accent, new Vector3(1.7f, 0f, -5.6f), new Vector3(0f, 20f, 0f), new Vector3(2.6f, 0.1f, 1.5f));
        AddPart(root, PrimitiveType.Cube, accent, new Vector3(-1.7f, 0f, -5.6f), new Vector3(0f, -20f, 0f), new Vector3(2.6f, 0.1f, 1.5f));

        // Twin fins, canted outwards.
        AddPart(root, PrimitiveType.Cube, accent, new Vector3(0.8f, 1.3f, -5.2f), new Vector3(0f, 0f, -15f), new Vector3(0.1f, 2.2f, 1.6f));
        AddPart(root, PrimitiveType.Cube, accent, new Vector3(-0.8f, 1.3f, -5.2f), new Vector3(0f, 0f, 15f), new Vector3(0.1f, 2.2f, 1.6f));
    }

    /// <summary>A glowing plume behind the nozzle. Starts hidden; the controller shows it in afterburner.</summary>
    public static GameObject AddAfterburnerFlame(GameObject root)
    {
        Material flame = FlightMaterials.CreateUnlit(new Color(1f, 0.6f, 0.2f));
        GameObject plume = AddPart(root, PrimitiveType.Sphere, flame,
            new Vector3(0f, 0f, -8.6f), Vector3.zero, new Vector3(0.8f, 0.8f, 4f));
        plume.name = "Afterburner";
        plume.SetActive(false);
        return plume;
    }

    /// <summary>A dark smoke trail from the tail. Starts off; the controller turns it on when badly damaged.</summary>
    public static TrailRenderer AddSmokeTrail(GameObject root)
    {
        GameObject go = new GameObject("Damage Smoke");
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, -7f);

        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.time = 3f;
        trail.startWidth = 1.5f;
        trail.endWidth = 7f;
        trail.sharedMaterial = FlightMaterials.CreateUnlit(new Color(0.15f, 0.15f, 0.15f));
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.emitting = false;
        return trail;
    }

    /// <summary>Airframe colliders. For the player, touching anything with these counts as a crash.</summary>
    public static void AddAirframeColliders(GameObject root)
    {
        BoxCollider fuselage = root.AddComponent<BoxCollider>();
        // Stops short of the tail so the nose can be raised on take-off without a tail strike.
        fuselage.center = new Vector3(0f, 0.1f, 1.5f);
        fuselage.size = new Vector3(1.4f, 1.2f, 10f);
        BoxCollider wing = root.AddComponent<BoxCollider>();
        wing.center = new Vector3(0f, 0f, -1.2f);
        wing.size = new Vector3(10.5f, 0.3f, 2.8f);
    }

    /// <summary>
    /// Tricycle landing gear with frictionless sphere wheels (AircraftController supplies
    /// rolling resistance, brakes and grip). Returns every gear object so it can be retracted.
    /// </summary>
    public static GameObject[] AddLandingGear(GameObject root)
    {
        Material strutMaterial = FlightMaterials.Create(new Color(0.7f, 0.7f, 0.72f), 0.5f);
        Material tire = FlightMaterials.Create(new Color(0.08f, 0.08f, 0.08f), 0.2f);

        // The main wheels sit just behind the centre of mass so the nose can rotate on take-off.
        Vector3[] wheels =
        {
            new Vector3(0f, -1.6f, 4f),        // nose
            new Vector3(-1.5f, -1.6f, -0.6f),  // left main
            new Vector3(1.5f, -1.6f, -0.6f),   // right main
        };

        List<GameObject> gear = new List<GameObject>();
        foreach (Vector3 w in wheels)
        {
            gear.Add(AddPart(root, PrimitiveType.Cube, strutMaterial,
                new Vector3(w.x, -0.95f, w.z), Vector3.zero, new Vector3(0.12f, 1.3f, 0.12f)));

            GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Sphere); // keeps its SphereCollider
            wheel.name = "Wheel";
            wheel.transform.SetParent(root.transform, false);
            wheel.transform.localPosition = w;
            wheel.transform.localScale = Vector3.one * 0.7f; // radius 0.35 m
            wheel.GetComponent<Renderer>().sharedMaterial = tire;
            MakeFrictionless(wheel.GetComponent<Collider>());
            gear.Add(wheel);
        }
        return gear.ToArray();
    }

    static GameObject AddPart(GameObject parent, PrimitiveType type, Material material,
        Vector3 position, Vector3 euler, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Collider collider = part.GetComponent<Collider>();
        if (collider != null) Object.DestroyImmediate(collider); // visual only
        part.transform.SetParent(parent.transform, false);
        part.transform.localPosition = position;
        part.transform.localEulerAngles = euler;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = material;
        return part;
    }

    static void MakeFrictionless(Collider collider)
    {
#if UNITY_6000_0_OR_NEWER
        PhysicsMaterial material = new PhysicsMaterial("Wheel");
        material.frictionCombine = PhysicsMaterialCombine.Minimum;
        material.bounceCombine = PhysicsMaterialCombine.Minimum;
#else
        PhysicMaterial material = new PhysicMaterial("Wheel");
        material.frictionCombine = PhysicMaterialCombine.Minimum;
        material.bounceCombine = PhysicMaterialCombine.Minimum;
#endif
        material.dynamicFriction = 0f;
        material.staticFriction = 0f;
        material.bounciness = 0f;
        collider.material = material;
    }
}
