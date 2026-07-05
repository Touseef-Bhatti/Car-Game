using UnityEngine;
using UnityEngine.UI;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class RealtimeMinimap : MonoBehaviour
{
    private const string GeneratedRootName = "Generated Realtime Minimap";
    private const int TextureSize = 768;
    private const float ViewRadiusMetres = 165f;

    private Transform generatedRoot;
    private Camera minimapCamera;
    private RenderTexture minimapTexture;
    private Transform trackedTarget;
    private RectTransform compassNeedle;
    private Texture2D circleTexture;
    private Sprite circleSprite;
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
            ? trackedTarget.position + trackedTarget.forward * 24f
            : ProceduralDrivingCity.StartPosition;
        float heading = trackedTarget != null ? trackedTarget.eulerAngles.y : 0f;

        minimapCamera.transform.position = new Vector3(focus.x, 280f, focus.z);
        minimapCamera.transform.rotation = Quaternion.Euler(90f, heading, 0f);
        if (compassNeedle != null)
        {
            compassNeedle.localRotation = Quaternion.Euler(0f, 0f, heading);
        }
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
        minimapCamera.farClipPlane = 650f;
        minimapCamera.clearFlags = CameraClearFlags.SolidColor;
        minimapCamera.backgroundColor = new Color(0.08f, 0.105f, 0.095f, 1f);
        minimapCamera.allowHDR = false;
        minimapCamera.allowMSAA = true;
        minimapCamera.useOcclusionCulling = false;
        minimapCamera.depth = -20f;

        minimapTexture = new RenderTexture(TextureSize, TextureSize, 16, RenderTextureFormat.ARGB32)
        {
            name = "Realtime Minimap Texture",
            antiAliasing = 4,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        minimapTexture.Create();
        minimapCamera.targetTexture = minimapTexture;
    }

    private void CreateMinimapInterface()
    {
        CreateCircularSprite();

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
            "Minimap Outer Bezel",
            canvasObject.transform,
            new Color(0.035f, 0.045f, 0.052f, 0.98f),
            circleSprite);
        RectTransform frameRect = frame.GetComponent<RectTransform>();
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.zero;
        frameRect.pivot = Vector2.zero;
        frameRect.anchoredPosition = new Vector2(24f, 24f);
        frameRect.sizeDelta = new Vector2(286f, 286f);

        GameObject maskObject = CreateUiImage(
            "Circular Map Viewport",
            frame.transform,
            Color.white,
            circleSprite);
        RectTransform maskRect = maskObject.GetComponent<RectTransform>();
        maskRect.anchorMin = new Vector2(0.5f, 0.5f);
        maskRect.anchorMax = new Vector2(0.5f, 0.5f);
        maskRect.pivot = new Vector2(0.5f, 0.5f);
        maskRect.anchoredPosition = Vector2.zero;
        maskRect.sizeDelta = new Vector2(266f, 266f);
        Mask mask = maskObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        var mapObject = new GameObject("Live Map", typeof(RectTransform), typeof(RawImage));
        mapObject.transform.SetParent(maskObject.transform, false);
        RawImage mapImage = mapObject.GetComponent<RawImage>();
        mapImage.texture = minimapTexture;
        mapImage.color = Color.white;
        mapImage.raycastTarget = false;

        RectTransform mapRect = mapObject.GetComponent<RectTransform>();
        mapRect.anchorMin = Vector2.zero;
        mapRect.anchorMax = Vector2.one;
        mapRect.offsetMin = Vector2.zero;
        mapRect.offsetMax = Vector2.zero;

        GameObject playerMarker = CreateUiText(
            "Player Direction Marker",
            frame.transform,
            "▲",
            27,
            new Color(0.08f, 0.92f, 1f, 1f));
        RectTransform markerRect = playerMarker.GetComponent<RectTransform>();
        markerRect.anchorMin = new Vector2(0.5f, 0.5f);
        markerRect.anchorMax = new Vector2(0.5f, 0.5f);
        markerRect.pivot = new Vector2(0.5f, 0.5f);
        markerRect.anchoredPosition = Vector2.zero;
        markerRect.sizeDelta = new Vector2(34f, 38f);

        GameObject compass = CreateUiImage(
            "Compass",
            frame.transform,
            new Color(0.02f, 0.03f, 0.035f, 0.88f),
            circleSprite);
        RectTransform compassRect = compass.GetComponent<RectTransform>();
        compassRect.anchorMin = new Vector2(1f, 1f);
        compassRect.anchorMax = new Vector2(1f, 1f);
        compassRect.pivot = new Vector2(1f, 1f);
        compassRect.anchoredPosition = new Vector2(-13f, -13f);
        compassRect.sizeDelta = new Vector2(58f, 58f);

        var needleObject = new GameObject("North Needle", typeof(RectTransform));
        needleObject.transform.SetParent(compass.transform, false);
        compassNeedle = needleObject.GetComponent<RectTransform>();
        compassNeedle.anchorMin = new Vector2(0.5f, 0.5f);
        compassNeedle.anchorMax = new Vector2(0.5f, 0.5f);
        compassNeedle.pivot = new Vector2(0.5f, 0.5f);
        compassNeedle.anchoredPosition = Vector2.zero;
        compassNeedle.sizeDelta = new Vector2(42f, 42f);

        GameObject northPointer = CreateUiImage(
            "North Pointer",
            compassNeedle,
            new Color(1f, 0.18f, 0.12f, 1f));
        RectTransform northPointerRect = northPointer.GetComponent<RectTransform>();
        northPointerRect.anchorMin = new Vector2(0.5f, 0.5f);
        northPointerRect.anchorMax = new Vector2(0.5f, 0.5f);
        northPointerRect.pivot = new Vector2(0.5f, 0f);
        northPointerRect.anchoredPosition = Vector2.zero;
        northPointerRect.sizeDelta = new Vector2(4f, 19f);

        GameObject northLabel = CreateUiText(
            "North Label",
            compass.transform,
            "N",
            12,
            Color.white);
        RectTransform northLabelRect = northLabel.GetComponent<RectTransform>();
        northLabelRect.anchorMin = new Vector2(0.5f, 1f);
        northLabelRect.anchorMax = new Vector2(0.5f, 1f);
        northLabelRect.pivot = new Vector2(0.5f, 1f);
        northLabelRect.anchoredPosition = new Vector2(0f, -3f);
        northLabelRect.sizeDelta = new Vector2(20f, 16f);

        GameObject navLabel = CreateUiText(
            "Navigation Label",
            frame.transform,
            "LIVE NAV",
            12,
            new Color(0.7f, 0.82f, 0.86f, 0.92f));
        RectTransform navLabelRect = navLabel.GetComponent<RectTransform>();
        navLabelRect.anchorMin = new Vector2(0.5f, 0f);
        navLabelRect.anchorMax = new Vector2(0.5f, 0f);
        navLabelRect.pivot = new Vector2(0.5f, 0f);
        navLabelRect.anchoredPosition = new Vector2(0f, 8f);
        navLabelRect.sizeDelta = new Vector2(90f, 24f);
    }

    private static GameObject CreateUiImage(
        string name,
        Transform parent,
        Color colour,
        Sprite sprite = null)
    {
        var imageObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = colour;
        image.sprite = sprite;
        image.raycastTarget = false;
        return imageObject;
    }

    private static GameObject CreateUiText(
        string name,
        Transform parent,
        string value,
        int fontSize,
        Color colour)
    {
        var textObject = new GameObject(name, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.text = value;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = colour;
        text.raycastTarget = false;
        return textObject;
    }

    private void CreateCircularSprite()
    {
        const int size = 128;
        circleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Minimap Circular Mask",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[size * size];
        Vector2 centre = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), centre);
                float alpha = 1f - Mathf.Clamp01(distance - radius + 1f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        circleTexture.SetPixels32(pixels);
        circleTexture.Apply(false, true);
        circleSprite = Sprite.Create(
            circleTexture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f);
        circleSprite.name = "Minimap Circular Sprite";
        circleSprite.hideFlags = HideFlags.HideAndDontSave;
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
        if (circleSprite != null)
        {
            DestroyGeneratedObject(circleSprite);
        }
        if (circleTexture != null)
        {
            DestroyGeneratedObject(circleTexture);
        }

        generatedRoot = null;
        minimapCamera = null;
        minimapTexture = null;
        trackedTarget = null;
        compassNeedle = null;
        circleSprite = null;
        circleTexture = null;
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
