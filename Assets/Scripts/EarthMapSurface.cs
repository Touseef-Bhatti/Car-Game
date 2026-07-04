using UnityEngine;
using UnityEngine.Rendering;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class EarthMapSurface : MonoBehaviour
{
    public const float WidthMetres = 2000f;
    public const float LengthMetres = 5000f;

    private const float GridSpacingMetres = 50f;
    private const float BoundaryThicknessMetres = 10f;
    private const float BoundaryHeightMetres = 100f;

    private Mesh generatedMesh;
    private Material generatedMaterial;

    private void OnEnable()
    {
        BuildSurface();
        BuildBoundaries();
    }

    private void OnDestroy()
    {
        DestroyGeneratedResources();
    }

    private void BuildSurface()
    {
        MeshFilter meshFilter = GetOrAddComponent<MeshFilter>();
        MeshRenderer meshRenderer = GetOrAddComponent<MeshRenderer>();
        BoxCollider solidEarthCollider = GetOrAddComponent<BoxCollider>();
        Rigidbody solidEarthBody = GetOrAddComponent<Rigidbody>();
        MeshCollider oldMeshCollider = GetComponent<MeshCollider>();

        DestroyGeneratedResources();
        generatedMesh = CreateFlatGrid();
        generatedMesh.name = "Earth Map 2km x 5km";
        generatedMesh.hideFlags = HideFlags.HideAndDontSave;

        meshFilter.sharedMesh = generatedMesh;

        // A thick box is more reliable for vehicle physics than a zero-thickness
        // mesh surface and prevents WheelColliders from tunnelling through earth.
        solidEarthCollider.center = new Vector3(0f, -1f, 0f);
        solidEarthCollider.size = new Vector3(WidthMetres, 2f, LengthMetres);
        solidEarthCollider.isTrigger = false;
        solidEarthBody.useGravity = false;
        solidEarthBody.isKinematic = true;
        solidEarthBody.collisionDetectionMode = CollisionDetectionMode.Discrete;
        solidEarthBody.interpolation = RigidbodyInterpolation.None;
        if (oldMeshCollider != null)
        {
            oldMeshCollider.enabled = false;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        if (shader != null)
        {
            generatedMaterial = new Material(shader)
            {
                name = "Earth Surface Material",
                color = new Color(0.30f, 0.20f, 0.10f, 1f),
                hideFlags = HideFlags.HideAndDontSave
            };

            if (generatedMaterial.HasProperty("_BaseColor"))
            {
                generatedMaterial.SetColor("_BaseColor", new Color(0.30f, 0.20f, 0.10f, 1f));
            }

            generatedMaterial.SetFloat("_Smoothness", 0f);
            meshRenderer.sharedMaterial = generatedMaterial;
        }

        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = true;
    }

    private static Mesh CreateFlatGrid()
    {
        int columns = Mathf.RoundToInt(WidthMetres / GridSpacingMetres) + 1;
        int rows = Mathf.RoundToInt(LengthMetres / GridSpacingMetres) + 1;
        var vertices = new Vector3[columns * rows];
        var normals = new Vector3[vertices.Length];
        var uv = new Vector2[vertices.Length];

        for (int row = 0; row < rows; row++)
        {
            float z01 = row / (float)(rows - 1);
            float z = Mathf.Lerp(-LengthMetres * 0.5f, LengthMetres * 0.5f, z01);

            for (int column = 0; column < columns; column++)
            {
                float x01 = column / (float)(columns - 1);
                int index = row * columns + column;
                vertices[index] = new Vector3(
                    Mathf.Lerp(-WidthMetres * 0.5f, WidthMetres * 0.5f, x01),
                    0f,
                    z);
                normals[index] = Vector3.up;
                uv[index] = new Vector2(x01, z01);
            }
        }

        var triangles = new int[(columns - 1) * (rows - 1) * 6];
        int triangleIndex = 0;

        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                int bottomLeft = row * columns + column;
                int topLeft = bottomLeft + columns;

                triangles[triangleIndex++] = bottomLeft;
                triangles[triangleIndex++] = topLeft;
                triangles[triangleIndex++] = bottomLeft + 1;
                triangles[triangleIndex++] = bottomLeft + 1;
                triangles[triangleIndex++] = topLeft;
                triangles[triangleIndex++] = topLeft + 1;
            }
        }

        var mesh = new Mesh
        {
            vertices = vertices,
            normals = normals,
            uv = uv,
            triangles = triangles
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    private void BuildBoundaries()
    {
        CreateBoundary(
            "Boundary North",
            new Vector3(0f, BoundaryHeightMetres * 0.5f, LengthMetres * 0.5f),
            new Vector3(WidthMetres + BoundaryThicknessMetres * 2f, BoundaryHeightMetres, BoundaryThicknessMetres));
        CreateBoundary(
            "Boundary South",
            new Vector3(0f, BoundaryHeightMetres * 0.5f, -LengthMetres * 0.5f),
            new Vector3(WidthMetres + BoundaryThicknessMetres * 2f, BoundaryHeightMetres, BoundaryThicknessMetres));
        CreateBoundary(
            "Boundary East",
            new Vector3(WidthMetres * 0.5f, BoundaryHeightMetres * 0.5f, 0f),
            new Vector3(BoundaryThicknessMetres, BoundaryHeightMetres, LengthMetres));
        CreateBoundary(
            "Boundary West",
            new Vector3(-WidthMetres * 0.5f, BoundaryHeightMetres * 0.5f, 0f),
            new Vector3(BoundaryThicknessMetres, BoundaryHeightMetres, LengthMetres));
    }

    private void CreateBoundary(string boundaryName, Vector3 localPosition, Vector3 size)
    {
        Transform boundary = transform.Find(boundaryName);
        if (boundary == null)
        {
            var boundaryObject = new GameObject(boundaryName);
            boundary = boundaryObject.transform;
            boundary.SetParent(transform, false);
        }

        boundary.localPosition = localPosition;
        boundary.localRotation = Quaternion.identity;
        boundary.localScale = Vector3.one;
        BoxCollider boxCollider = boundary.GetComponent<BoxCollider>();
        if (boxCollider == null)
        {
            boxCollider = boundary.gameObject.AddComponent<BoxCollider>();
        }

        boxCollider.center = Vector3.zero;
        boxCollider.size = size;
        boxCollider.isTrigger = false;
    }

    private T GetOrAddComponent<T>() where T : Component
    {
        T component = GetComponent<T>();
        return component != null ? component : gameObject.AddComponent<T>();
    }

    private void DestroyGeneratedResources()
    {
        DestroyGeneratedObject(generatedMesh);
        DestroyGeneratedObject(generatedMaterial);
        generatedMesh = null;
        generatedMaterial = null;
    }

    private static void DestroyGeneratedObject(Object generatedObject)
    {
        if (generatedObject == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Destroy(generatedObject);
        }
        else
        {
            DestroyImmediate(generatedObject);
        }
    }
}
