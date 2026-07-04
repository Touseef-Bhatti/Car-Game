using UnityEngine;
using UnityEngine.UI;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class RealtimeMinimap : MonoBehaviour
{
    private const string GeneratedRootName = "Generated Realtime Minimap";
    private const int TextureSize = 512;
    private const float ViewRadiusMetres = 320f;

    private Transform generatedRoot;
    private Camera minimapCamera;
    private RenderTexture minimapTexture;
    private Transform trackedTarget;
    private int targetSearchCountdown;

    private void OnEnable()
    {
        BuildMinimap();
    }

    private void LateUpdate()
    {
        if (minimapCamera == null)
        {
            return;
        }

        if (trackedTarget == null)
        {
            targetSearchCountdown--;
            if (targetSearchCountdown <= 0)
            {
                FindPlayerTarget();
                targetSearchCountdown = 60;
            }
        }

        Vector3 focus = trackedTarget != null
            ? trackedTarget.position
            : ProceduralDrivingCity.StartPosition;

        minimapCamera.transform.position = new Vector3(focus.x, 420f, focus.z);
        minimapCamera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
    }

    private void OnDestroy()
    {
        DestroyMinimap();
    }

    [ContextMenu("Rebuild Realtime Minimap")]
    public void BuildMinimap()
    {
        DestroyMinimap();

        var rootObject = new GameObject(GeneratedRootName);
        rootObject.hideFlags = HideFlags.DontSaveInEditor;
        generatedRoot = rootObject.transform;
        generatedRoot.SetParent(transform, false);

        CreateMinimapCamera();
        CreateMinimapInterface();
        FindPlayerTarget();
    }

    private void CreateMinimapCamera()
    {
        var cameraObject = new GameObject("Minimap Camera");
        cameraObject.transform.SetParent(generatedRoot, false);
        minimapCamera = cameraObject.AddComponent<Camera>();
        minimapCamera.orthographic = true;
        minimapCamera.orthographicSize = ViewRadiusMetres;
        minimapCamera.nearClipPlane = 0.3f;
        minimapCamera.farClipPlane = 900f;
        minimapCamera.clearFlags = CameraClearFlags.SolidColor;
        minimapCamera.backgroundColor = new Color(0.13f, 0.18f, 0.12f, 1f);
        minimapCamera.allowHDR = false;
        minimapCamera.allowMSAA = true;
        minimapCamera.depth = -20f;

        minimapTexture = new RenderTexture(TextureSize, TextureSize, 16, RenderTextureFormat.ARGB32)
        {
            name = "Realtime Minimap Texture",
            antiAliasing = 2,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        minimapTexture.Create();
        minimapCamera.targetTexture = minimapTexture;
    }

    private void CreateMinimapInterface()
    {
        var canvasObject = new GameObject(
            "Minimap Canvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(generatedRoot, false);

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject frame = CreateUiImage(
            "Minimap Frame",
            canvasObject.transform,
            new Color(0.02f, 0.025f, 0.03f, 0.94f));
        RectTransform frameRect = frame.GetComponent<RectTransform>();
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.zero;
        frameRect.pivot = Vector2.zero;
        frameRect.anchoredPosition = new Vector2(24f, 24f);
        frameRect.sizeDelta = new Vector2(272f, 272f);

        var mapObject = new GameObject("Live Map", typeof(RectTransform), typeof(RawImage));
        mapObject.transform.SetParent(frame.transform, false);
        RawImage mapImage = mapObject.GetComponent<RawImage>();
        mapImage.texture = minimapTexture;
        mapImage.color = Color.white;
        mapImage.raycastTarget = false;

        RectTransform mapRect = mapObject.GetComponent<RectTransform>();
        mapRect.anchorMin = Vector2.zero;
        mapRect.anchorMax = Vector2.one;
        mapRect.offsetMin = new Vector2(8f, 8f);
        mapRect.offsetMax = new Vector2(-8f, -8f);

        GameObject playerMarker = CreateUiImage(
            "Player Centre Marker",
            frame.transform,
            new Color(0.1f, 0.95f, 1f, 1f));
        RectTransform markerRect = playerMarker.GetComponent<RectTransform>();
        markerRect.anchorMin = new Vector2(0.5f, 0.5f);
        markerRect.anchorMax = new Vector2(0.5f, 0.5f);
        markerRect.pivot = new Vector2(0.5f, 0.5f);
        markerRect.anchoredPosition = Vector2.zero;
        markerRect.sizeDelta = new Vector2(12f, 18f);

        GameObject northMarker = CreateUiImage(
            "North Marker",
            frame.transform,
            new Color(0.95f, 0.18f, 0.12f, 1f));
        RectTransform northRect = northMarker.GetComponent<RectTransform>();
        northRect.anchorMin = new Vector2(0.5f, 1f);
        northRect.anchorMax = new Vector2(0.5f, 1f);
        northRect.pivot = new Vector2(0.5f, 1f);
        northRect.anchoredPosition = new Vector2(0f, -10f);
        northRect.sizeDelta = new Vector2(7f, 18f);
    }

    private static GameObject CreateUiImage(string name, Transform parent, Color colour)
    {
        var imageObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = colour;
        image.raycastTarget = false;
        return imageObject;
    }

    private void FindPlayerTarget()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        trackedTarget = player != null ? player.transform : null;
    }

    private void DestroyMinimap()
    {
        Transform existing = transform.Find(GeneratedRootName);
        if (existing != null)
        {
            DestroyGeneratedObject(existing.gameObject);
        }

        if (minimapTexture != null)
        {
            minimapTexture.Release();
            DestroyGeneratedObject(minimapTexture);
        }

        generatedRoot = null;
        minimapCamera = null;
        minimapTexture = null;
        trackedTarget = null;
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
