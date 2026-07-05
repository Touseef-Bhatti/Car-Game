using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class RickshawMaterialUrpFixer
{
    private const string MaterialRoot =
        "Assets/XR_Interactive/Low_Poly_Auto_Rickshaws/material";

    static RickshawMaterialUrpFixer()
    {
        EditorApplication.delayCall += ConvertImportedMaterials;
    }

    [MenuItem("Tools/Traffic/Repair Rickshaw URP Materials")]
    private static void ConvertImportedMaterials()
    {
        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null)
        {
            Debug.LogError(
                "URP/Lit shader was not found. Rickshaw materials were not changed.");
            return;
        }

        string[] materialGuids = AssetDatabase.FindAssets(
            "t:Material",
            new[] { MaterialRoot });
        int convertedCount = 0;

        foreach (string guid in materialGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null || material.shader == urpLit)
            {
                continue;
            }

            Texture albedo = GetTexture(material, "_BaseMap", "_MainTex");
            Texture normal = GetTexture(material, "_BumpMap");
            Texture metallic = GetTexture(material, "_MetallicGlossMap");
            Texture emission = GetTexture(material, "_EmissionMap");
            Color baseColour = GetColour(material, "_BaseColor", "_Color", Color.white);
            Color emissionColour = GetColour(
                material,
                "_EmissionColor",
                null,
                Color.black);
            float smoothness = GetFloat(
                material,
                "_Smoothness",
                "_Glossiness",
                0.45f);
            Vector2 albedoScale = material.HasProperty("_MainTex")
                ? material.GetTextureScale("_MainTex")
                : Vector2.one;
            Vector2 albedoOffset = material.HasProperty("_MainTex")
                ? material.GetTextureOffset("_MainTex")
                : Vector2.zero;

            material.shader = urpLit;
            material.SetTexture("_BaseMap", albedo);
            material.SetColor("_BaseColor", baseColour);
            material.SetTextureScale("_BaseMap", albedoScale);
            material.SetTextureOffset("_BaseMap", albedoOffset);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_AlphaClip", 0f);

            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }
            else
            {
                material.DisableKeyword("_NORMALMAP");
            }

            if (metallic != null)
            {
                material.SetTexture("_MetallicGlossMap", metallic);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                material.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (emission != null)
            {
                material.SetTexture("_EmissionMap", emission);
                material.SetColor("_EmissionColor", emissionColour);
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                material.SetColor("_EmissionColor", Color.black);
                material.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(material);
            convertedCount++;
        }

        if (convertedCount > 0)
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                "Converted "
                + convertedCount
                + " rickshaw materials to URP/Lit while preserving texture maps.");
        }
    }

    private static Texture GetTexture(
        Material material,
        string firstProperty,
        string secondProperty = null)
    {
        if (material.HasProperty(firstProperty))
        {
            Texture texture = material.GetTexture(firstProperty);
            if (texture != null)
            {
                return texture;
            }
        }
        return !string.IsNullOrEmpty(secondProperty)
               && material.HasProperty(secondProperty)
            ? material.GetTexture(secondProperty)
            : null;
    }

    private static Color GetColour(
        Material material,
        string firstProperty,
        string secondProperty,
        Color fallback)
    {
        if (material.HasProperty(firstProperty))
        {
            return material.GetColor(firstProperty);
        }
        return !string.IsNullOrEmpty(secondProperty)
               && material.HasProperty(secondProperty)
            ? material.GetColor(secondProperty)
            : fallback;
    }

    private static float GetFloat(
        Material material,
        string firstProperty,
        string secondProperty,
        float fallback)
    {
        if (material.HasProperty(firstProperty))
        {
            return material.GetFloat(firstProperty);
        }
        return material.HasProperty(secondProperty)
            ? material.GetFloat(secondProperty)
            : fallback;
    }
}
