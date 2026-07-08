using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class ProceduralDrivingCity : MonoBehaviour
{
    public static readonly Vector3 StartPosition = new Vector3(-700f, 0f, -900f);
    public static Vector3 FinishPosition { get; private set; } = new Vector3(420f, 0f, 1480f);
    public static float FinishDisplacementMetres { get; private set; } = 2630f;

    private const string GeneratedRootName = "Generated Driving City";
    private const string ManualBoundaryRootName =
        "Manual Road Safety Boundaries";
    private const string IntersectionOneRoadClosedBoardName =
        "Road Closed Board After Intersection 1";
    private const string RoadClosedBoardConesName =
        "Colored Cones In Front";
    private const float RoadY = 0.08f;
    private const float RoadThickness = 0.12f;
    // Wide enough for two divided roads, including their outside boundaries.
    private const float RoadOverlapClearance = 34f;
    private const float SharedJunctionAllowance = 135f;
    private const float RoadEndGap = 10f;
    private const float EndpointApproachLength = 100f;
    private const float EndpointBranchLength = 100f;
    private const int CurrentRoadTopologyVersion = 6;
    private const int CurrentCityLayoutVersion = 1;
    private const float ExistingCurveBranchProgress = 0.60f;
    private const float NewBranchStraightLength = 500f;
    private const float OppositeCurveStraightLength = 300f;
    private const float FlyoverConnectionProgress = 0.82f;
    private const float FlyoverSideExitOverlap = 0.65f;
    private const float FlyoverClearance = 14f;
    private const float BuildingRoadEdgeBuffer = 7f;
    private const float BuildingJunctionBuffer = 26f;
    private const int RoadTextureSize = 2048;
    private const float AsphaltTextureWorldScale = 8f;
    private const float RoadBoundaryEdgeClearance = 0.9f;
    private const float BoundaryRouteEndOpening = 18f;
    private const float BoundaryJunctionOpening = 24f;
    private const float Boundary005TotalLength = 700.8f;
    private const int Boundary005PartCount = 5;
    private const float Boundary005PartLength =
        Boundary005TotalLength / Boundary005PartCount;

    [SerializeField] private int mapSeed = 74026;
    [SerializeField, HideInInspector] private int generatedRoadTopologyVersion;
    [SerializeField, HideInInspector] private int generatedCityLayoutVersion;
    [Header("Editable road generation")]
    [SerializeField, Min(1f)] private float mainRoadWidth = 14f;
    [SerializeField, Min(0.1f)] private float roadWidthMultiplier = 1.35f;
    [SerializeField, Min(0.05f)] private float roadBoundaryWidth = 0.65f;
    [SerializeField, Min(0.05f)] private float roadBoundaryHeight = 1.15f;
    [SerializeField, Min(1f)] private float curvedRoadEntryDistance = 100f;
    [SerializeField, Min(1f)] private float curvedRoadLengthAlongMain = 420f;
    [SerializeField] private float curvedRoadSideOffset = 115f;
    [Header("Construction props (Assets/3dObjects)")]
    [SerializeField] private GameObject trafficConePrefab;
    [SerializeField] private GameObject roadClosedSignPrefab;
    [Header("Bot traffic")]
    [SerializeField] private GameObject[] rickshawPrefabs;
    [SerializeField] private GameObject jeepPrefab;
    [Header("Sky")]
    [SerializeField] private Material[] skyboxes;

    private readonly List<Material> generatedMaterials = new List<Material>();
    private readonly List<Texture2D> generatedTextures = new List<Texture2D>();
    private readonly List<Vector3[]> generatedMainRoutes = new List<Vector3[]>();
    private readonly List<RoadClearanceRoute> generatedRoadClearanceRoutes =
        new List<RoadClearanceRoute>();
    private readonly List<Vector3> generatedIntersectionPoints = new List<Vector3>();
    private Transform generatedRoot;
    private int manualBoundarySequence;
    private bool keepExistingManualBoundaryLayout;
    private float[,] nextTrafficSpawnDistance;

    private Material asphalt;
    private Material fadedAsphalt;
    private Material asphaltPatch;
    private Material roadCrack;
    private Material shoulderDust;
    private Material roadWhite;
    private Material roadYellow;
    private Material concrete;
    private Material roadBoundary;
    private Material startGreen;
    private Material finishRed;
    private Material darkGlass;

    private struct RoadClearanceRoute
    {
        public readonly Vector3[] Points;
        public readonly float HalfWidth;

        public RoadClearanceRoute(Vector3[] points, float halfWidth)
        {
            Points = points;
            HalfWidth = halfWidth;
        }
    }

    private void OnEnable()
    {
        if (Application.isPlaying)
        {
            SelectRandomSkybox();
            ChooseRandomFinish();
            generatedRoot = transform.Find(GeneratedRootName);
            if (generatedRoot == null)
            {
                // Keep the game playable even if the generated hierarchy was
                // not saved in the scene. Boundary generation is disabled, so
                // this fallback cannot replace the user's manual boundaries.
                RebuildCity();
                generatedRoot = transform.Find(GeneratedRootName);
            }
            return;
        }

        // Generate once in Edit Mode. After the hierarchy has been saved, it
        // becomes the authoritative city and all manual transform edits stay.
        ChooseRandomFinish();
        PreserveExistingRoadSafetyBoundaries();
        ApplyPermanentBoundaryOverrides();
        generatedRoot = transform.Find(GeneratedRootName);
        if (generatedRoot != null)
        {
            if (generatedRoadTopologyVersion != CurrentRoadTopologyVersion)
            {
                DestroyGeneratedCity();
                DestroyManualRoadSafetyBoundaries();
                generatedRoadTopologyVersion = CurrentRoadTopologyVersion;
                RebuildCity();
                return;
            }
            if (generatedCityLayoutVersion != CurrentCityLayoutVersion)
            {
                DestroyGeneratedCity();
                generatedCityLayoutVersion = CurrentCityLayoutVersion;
                RebuildCity();
                return;
            }

            EnsureManualRoadSafetyBoundaries();
            EnsureIntersectionOneRoadClosedBoard();
            return;
        }

        RebuildCity();
    }

    private void SelectRandomSkybox()
    {
        if (skyboxes == null || skyboxes.Length == 0)
        {
            return;
        }

        Material selectedSkybox = skyboxes[Random.Range(0, skyboxes.Length)];
        if (selectedSkybox != null)
        {
            RenderSettings.skybox = selectedSkybox;
            DynamicGI.UpdateEnvironment();
        }
    }

    [ContextMenu("Rebuild Driving City (replaces manual edits)")]
    public void RebuildCity()
    {
        if (Application.isPlaying
            && transform.Find(GeneratedRootName) != null)
        {
            Debug.LogWarning(
                "The existing driving city will not be replaced during Play Mode.",
                this);
            return;
        }

        DestroyGeneratedCity();
        DestroyMaterials();
        generatedMainRoutes.Clear();
        generatedRoadClearanceRoutes.Clear();
        generatedIntersectionPoints.Clear();
        generatedRoadTopologyVersion = CurrentRoadTopologyVersion;
        generatedCityLayoutVersion = CurrentCityLayoutVersion;
        ChooseRandomFinish();
        CreateMaterials();

        var rootObject = new GameObject(GeneratedRootName);
        generatedRoot = rootObject.transform;
        generatedRoot.SetParent(transform, false);

        PrepareManualBoundaryGeneration();
        Transform roads = CreateGroup("Road Network");
        BuildRoadNetwork(roads);
        ResetTrafficSpawnSpacing();

        Transform botTraffic = CreateGroup("20 Rickshaw Bots");
        BuildRickshawTraffic(botTraffic);

        Transform jeepTraffic = CreateGroup("20 Jeep Bots");
        BuildJeepTraffic(jeepTraffic);

        Transform constructionProps = CreateGroup("Random Construction Props");
        BuildRandomConstructionProps(constructionProps);

        Transform intersections = CreateGroup("Intersections");
        BuildIntersections(intersections);

        Transform checkpoints = CreateGroup("Start and Finish");
        BuildStartAndFinish(checkpoints);

        Transform buildings = CreateGroup("20 Building Designs");
        BuildBuildings(buildings);

#if UNITY_EDITOR
        if (!Application.isPlaying && gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    private void BuildRoadNetwork(Transform parent)
    {
        Vector3 forward = GetRaceDirection();
        Vector3 left = new Vector3(-forward.z, 0f, forward.x);
        Vector3 right = -left;
        Vector3 curvedRoadEntry = StartPosition + forward * curvedRoadEntryDistance;
        Vector3 curvedRoadExit =
            curvedRoadEntry + forward * curvedRoadLengthAlongMain;
        float rightSideSpacing =
            Mathf.Max(210f, Mathf.Abs(curvedRoadSideOffset) + 70f);
        Vector3 rightSideStraightStart =
            curvedRoadExit + forward * 210f + right * rightSideSpacing;
        Vector3 flyoverRoadAnchor =
            rightSideStraightStart
            + forward * (OppositeCurveStraightLength * FlyoverConnectionProgress);
        Vector3 rightSideStraightEnd =
            rightSideStraightStart + forward * OppositeCurveStraightLength;
        Vector3 oppositeCurveRejoin =
            curvedRoadExit
            + forward * (230f + OppositeCurveStraightLength + 360f);
        Vector3 flyoverSideExit =
            flyoverRoadAnchor
            + left * (mainRoadWidth * roadWidthMultiplier - FlyoverSideExitOverlap);
        Vector3[] startToFinishRoad =
        {
            StartPosition,
            curvedRoadEntry,
            curvedRoadExit,
            oppositeCurveRejoin,
            FinishPosition
        };
        Vector3[] originalCurvedRoad = BuildShallowCurvedConnector(
            curvedRoadEntry,
            curvedRoadExit,
            forward,
            left);
        int branchJunctionIndex;
        Vector3[] curvedRoad = InsertPointAtProgress(
            originalCurvedRoad,
            ExistingCurveBranchProgress,
            out branchJunctionIndex);
        Vector3 branchJunction = curvedRoad[branchJunctionIndex];
        Vector3 branchDirection =
            GetDirectionAtProgress(curvedRoad, ExistingCurveBranchProgress);
        Vector3 branchStraightEnd =
            branchJunction + branchDirection * NewBranchStraightLength;

        Vector3[] outwardCurve = SampleCubicBezier(
            curvedRoadExit,
            curvedRoadExit + forward * 125f + right * 22f,
            rightSideStraightStart - forward * 125f - right * 16f,
            rightSideStraightStart,
            14);
        Vector3[] oppositeCurve = SampleCubicBezier(
            rightSideStraightEnd,
            rightSideStraightEnd + forward * 140f + right * 26f,
            oppositeCurveRejoin - forward * 175f + right * 72f,
            oppositeCurveRejoin,
            18);
        Vector3[] rightSideExtension = CombinePaths(
            outwardCurve,
            new[]
            {
                rightSideStraightStart,
                flyoverRoadAnchor,
                rightSideStraightEnd
            },
            oppositeCurve);
        int flyoverConnectionIndex = FindClosestPointIndex(
            rightSideExtension,
            flyoverRoadAnchor);
        Vector3[] branchStraight =
        {
            branchJunction,
            branchStraightEnd
        };
        Vector3[] flyover = BuildFlyoverPath(
            branchStraightEnd,
            branchDirection,
            flyoverSideExit,
            forward);
        Vector3[] flyoverRoute = CombinePaths(branchStraight, flyover);

        generatedMainRoutes.Add(startToFinishRoad);
        generatedMainRoutes.Add(curvedRoad);
        generatedMainRoutes.Add(rightSideExtension);
        generatedMainRoutes.Add(flyoverRoute);
        CreateUndividedRoad(
            "Start to Finish Road",
            startToFinishRoad,
            mainRoadWidth,
            parent,
            new HashSet<int> { 1, 2, 3 });
        CreateUndividedRoad(
            "100m C-Shaped Two-Way Road",
            curvedRoad,
            mainRoadWidth,
            parent,
            new HashSet<int> { branchJunctionIndex });
        CreateUndividedRoad(
            "Right-Side 300m Straight and Opposite Curve",
            rightSideExtension,
            mainRoadWidth,
            parent,
            new HashSet<int> { flyoverConnectionIndex });
        CreateUndividedRoad(
            "60 Percent Branch - 500m Straight",
            branchStraight,
            mainRoadWidth,
            parent);
        CreateFlyoverRoad(
            "Flyover to Right-Side Curved Road",
            flyover,
            mainRoadWidth,
            parent);

        generatedIntersectionPoints.Add(curvedRoadEntry);
        generatedIntersectionPoints.Add(curvedRoadExit);
        generatedIntersectionPoints.Add(branchJunction);
        generatedIntersectionPoints.Add(flyoverRoadAnchor);
        generatedIntersectionPoints.Add(oppositeCurveRejoin);
    }

    private Vector3[] BuildShallowCurvedConnector(
        Vector3 entry,
        Vector3 exit,
        Vector3 forward,
        Vector3 side)
    {
        const int segmentCount = 24;
        float signedSideOffset =
            Mathf.Sign(Mathf.Approximately(curvedRoadSideOffset, 0f)
                ? 1f
                : curvedRoadSideOffset)
            * Mathf.Max(Mathf.Abs(curvedRoadSideOffset), 165f);
        Vector3 firstControl =
            entry + forward * 125f + side * signedSideOffset;
        Vector3 secondControl =
            exit - forward * 125f + side * signedSideOffset;
        var points = new Vector3[segmentCount + 1];

        for (int i = 0; i <= segmentCount; i++)
        {
            float t = i / (float)segmentCount;
            float inverseT = 1f - t;
            points[i] =
                inverseT * inverseT * inverseT * entry
                + 3f * inverseT * inverseT * t * firstControl
                + 3f * inverseT * t * t * secondControl
                + t * t * t * exit;
            points[i].y = 0f;
        }

        return points;
    }

    private static Vector3[] InsertPointAtProgress(
        Vector3[] path,
        float progress,
        out int insertedIndex)
    {
        float targetDistance = CalculatePathLength(path) * Mathf.Clamp01(progress);
        float travelled = 0f;
        var points = new List<Vector3>(path.Length + 1) { path[0] };

        for (int i = 0; i < path.Length - 1; i++)
        {
            Vector3 start = path[i];
            Vector3 end = path[i + 1];
            float segmentLength = Vector3.Distance(start, end);
            if (travelled + segmentLength >= targetDistance)
            {
                float segmentProgress =
                    (targetDistance - travelled) / Mathf.Max(segmentLength, 0.001f);
                Vector3 junction = Vector3.Lerp(start, end, segmentProgress);
                if (Vector3.Distance(points[points.Count - 1], junction) > 0.05f)
                {
                    points.Add(junction);
                }
                insertedIndex = points.Count - 1;
                if (Vector3.Distance(junction, end) > 0.05f)
                {
                    points.Add(end);
                }
                for (int remainder = i + 2; remainder < path.Length; remainder++)
                {
                    points.Add(path[remainder]);
                }
                return points.ToArray();
            }

            points.Add(end);
            travelled += segmentLength;
        }

        insertedIndex = points.Count - 1;
        return points.ToArray();
    }

    private static Vector3[] SampleCubicBezier(
        Vector3 start,
        Vector3 firstControl,
        Vector3 secondControl,
        Vector3 end,
        int segmentCount)
    {
        var points = new Vector3[segmentCount + 1];
        for (int i = 0; i <= segmentCount; i++)
        {
            float t = i / (float)segmentCount;
            float inverseT = 1f - t;
            points[i] =
                inverseT * inverseT * inverseT * start
                + 3f * inverseT * inverseT * t * firstControl
                + 3f * inverseT * t * t * secondControl
                + t * t * t * end;
        }
        return points;
    }

    private static Vector3[] CombinePaths(params Vector3[][] paths)
    {
        var combined = new List<Vector3>();
        for (int pathIndex = 0; pathIndex < paths.Length; pathIndex++)
        {
            Vector3[] path = paths[pathIndex];
            for (int pointIndex = 0; pointIndex < path.Length; pointIndex++)
            {
                Vector3 point = path[pointIndex];
                if (combined.Count == 0
                    || Vector3.Distance(combined[combined.Count - 1], point) > 0.05f)
                {
                    combined.Add(point);
                }
            }
        }
        return combined.ToArray();
    }

    private static int FindClosestPointIndex(Vector3[] path, Vector3 point)
    {
        int closestIndex = 0;
        float closestDistance = float.MaxValue;
        for (int i = 0; i < path.Length; i++)
        {
            float distance = (path[i] - point).sqrMagnitude;
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closestIndex = i;
            }
        }
        return closestIndex;
    }

    private static Vector3[] BuildFlyoverPath(
        Vector3 start,
        Vector3 startDirection,
        Vector3 connection,
        Vector3 connectionDirection)
    {
        Vector3[] horizontalPath = SampleCubicBezier(
            start,
            start + startDirection.normalized * 155f,
            connection - connectionDirection.normalized * 165f,
            connection,
            22);
        for (int i = 0; i < horizontalPath.Length; i++)
        {
            float progress = i / (float)(horizontalPath.Length - 1);
            horizontalPath[i].y =
                Mathf.Sin(progress * Mathf.PI) * FlyoverClearance;
        }
        return horizontalPath;
    }

    private void BuildRickshawTraffic(Transform parent)
    {
        if (rickshawPrefabs == null || rickshawPrefabs.Length == 0)
        {
            return;
        }

        const int botCount = 20;
        const float trafficLaneOffset = 3.35f;
        var random = new System.Random(mapSeed + 4821);
        int colourVariantCount = Mathf.Min(5, rickshawPrefabs.Length);
        int[] colourAssignments = new int[botCount];
        for (int i = 0; i < botCount; i++)
        {
            colourAssignments[i] = i % colourVariantCount;
        }
        for (int i = colourAssignments.Length - 1; i > 0; i--)
        {
            int swapIndex = random.Next(0, i + 1);
            (colourAssignments[i], colourAssignments[swapIndex]) =
                (colourAssignments[swapIndex], colourAssignments[i]);
        }

        for (int botIndex = 0; botIndex < botCount; botIndex++)
        {
            int colourIndex = colourAssignments[botIndex];
            GameObject prefab = rickshawPrefabs[colourIndex % rickshawPrefabs.Length];
            if (prefab == null)
            {
                continue;
            }

            bool drivesTowardsFinish = botIndex % 2 == 0;
            int preferredRoute = (botIndex / 2) % generatedMainRoutes.Count;
            float startingProgress = GetSpacedTrafficProgress(
                preferredRoute,
                drivesTowardsFinish,
                random,
                out int assignedRouteIndex);
            Vector3[] assignedRoute = generatedMainRoutes[assignedRouteIndex];
            float laneOffset = drivesTowardsFinish
                ? trafficLaneOffset
                : -trafficLaneOffset;
            laneOffset += ((float)random.NextDouble() - 0.5f) * 0.35f;
            float speedKph = 40f + (float)random.NextDouble() * 40f;

            GameObject botObject = Instantiate(prefab, parent);
            botObject.name = "Rickshaw Bot "
                             + (botIndex + 1).ToString("00")
                             + " - "
                             + speedKph.ToString("0")
                             + " kmh";
            RickshawBotController controller =
                botObject.GetComponent<RickshawBotController>();
            if (controller == null)
            {
                controller = botObject.AddComponent<RickshawBotController>();
            }
            controller.Initialize(
                assignedRoute,
                startingProgress,
                laneOffset,
                speedKph,
                drivesTowardsFinish,
                mapSeed + botIndex * 97,
                675f);
        }
    }

    private void BuildJeepTraffic(Transform parent)
    {
        if (jeepPrefab == null)
        {
            return;
        }

        const int botCount = 20;
        const float trafficLaneOffset = 3.2f;
        var random = new System.Random(mapSeed + 8167);

        for (int botIndex = 0; botIndex < botCount; botIndex++)
        {
            bool drivesTowardsFinish = botIndex % 2 == 0;
            int preferredRoute =
                (botIndex / 2 + 1) % generatedMainRoutes.Count;
            float startingProgress = GetSpacedTrafficProgress(
                preferredRoute,
                drivesTowardsFinish,
                random,
                out int assignedRouteIndex);
            Vector3[] assignedRoute = generatedMainRoutes[assignedRouteIndex];
            float laneOffset = drivesTowardsFinish
                ? trafficLaneOffset
                : -trafficLaneOffset;
            laneOffset += ((float)random.NextDouble() - 0.5f) * 0.28f;
            float speedKph = 80f + (float)random.NextDouble() * 60f;

            var botObject = new GameObject(
                "Jeep Bot "
                + (botIndex + 1).ToString("00")
                + " - "
                + speedKph.ToString("0")
                + " kmh");
            botObject.transform.SetParent(parent, false);

            GameObject model = Instantiate(jeepPrefab, botObject.transform);
            model.name = "Jeep Renegade Visual";
            PrepareTrafficVehicleModel(model.transform, botObject.transform, 4.45f);

            RickshawBotController controller =
                botObject.AddComponent<RickshawBotController>();
            controller.Initialize(
                assignedRoute,
                startingProgress,
                laneOffset,
                speedKph,
                drivesTowardsFinish,
                mapSeed + 11000 + botIndex * 131,
                1450f);
        }
    }

    private void ResetTrafficSpawnSpacing()
    {
        nextTrafficSpawnDistance =
            new float[Mathf.Max(generatedMainRoutes.Count, 1), 2];
        for (int routeIndex = 0;
             routeIndex < generatedMainRoutes.Count;
             routeIndex++)
        {
            nextTrafficSpawnDistance[routeIndex, 0] = 35f;
            nextTrafficSpawnDistance[routeIndex, 1] = 35f;
        }
    }

    private float GetSpacedTrafficProgress(
        int preferredRoute,
        bool drivesTowardsFinish,
        System.Random random,
        out int assignedRouteIndex)
    {
        if (nextTrafficSpawnDistance == null)
        {
            ResetTrafficSpawnSpacing();
        }

        int directionIndex = drivesTowardsFinish ? 0 : 1;
        for (int attempt = 0;
             attempt < generatedMainRoutes.Count;
             attempt++)
        {
            int routeIndex =
                (preferredRoute + attempt) % generatedMainRoutes.Count;
            float routeLength =
                CalculatePathLength(generatedMainRoutes[routeIndex]);
            float spawnDistance =
                nextTrafficSpawnDistance[routeIndex, directionIndex];
            if (spawnDistance > routeLength - 25f)
            {
                continue;
            }

            // Every following vehicle in this lane starts 50-100 metres away.
            nextTrafficSpawnDistance[routeIndex, directionIndex] +=
                50f + (float)random.NextDouble() * 50f;
            assignedRouteIndex = routeIndex;
            float progress = spawnDistance / Mathf.Max(routeLength, 1f);
            return drivesTowardsFinish
                ? Mathf.Clamp01(progress)
                : Mathf.Clamp01(1f - progress);
        }

        // The long main route has ample room for overflow from the short
        // curved road while preserving the requested spacing.
        assignedRouteIndex = 0;
        float fallbackLength =
            CalculatePathLength(generatedMainRoutes[assignedRouteIndex]);
        float fallbackDistance =
            nextTrafficSpawnDistance[assignedRouteIndex, directionIndex];
        nextTrafficSpawnDistance[assignedRouteIndex, directionIndex] +=
            50f + (float)random.NextDouble() * 50f;
        float fallbackProgress =
            Mathf.Repeat(fallbackDistance, Mathf.Max(fallbackLength - 50f, 1f))
            / Mathf.Max(fallbackLength, 1f);
        return drivesTowardsFinish
            ? fallbackProgress
            : 1f - fallbackProgress;
    }

    private static void PrepareTrafficVehicleModel(
        Transform model,
        Transform vehicleRoot,
        float targetLength)
    {
        model.localPosition = Vector3.zero;
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one;
        foreach (Camera importedCamera in model.GetComponentsInChildren<Camera>(true))
        {
            importedCamera.enabled = false;
        }
        foreach (Light importedLight in model.GetComponentsInChildren<Light>(true))
        {
            importedLight.enabled = false;
        }

        Bounds bounds = CalculateRendererBounds(model);
        if (bounds.size.x > bounds.size.z)
        {
            model.localRotation = Quaternion.Euler(0f, 90f, 0f);
            bounds = CalculateRendererBounds(model);
        }

        float scale = targetLength / Mathf.Max(bounds.size.z, 0.01f);
        model.localScale *= scale;
        bounds = CalculateRendererBounds(model);

        Vector3 localCentre = vehicleRoot.InverseTransformPoint(bounds.center);
        float localBottom = vehicleRoot.InverseTransformPoint(
            new Vector3(bounds.center.x, bounds.min.y, bounds.center.z)).y;
        model.localPosition += new Vector3(
            -localCentre.x,
            -localBottom,
            -localCentre.z);
    }

    private static Bounds CalculateRendererBounds(Transform root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            return new Bounds(root.position, Vector3.one);
        }

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }
        return bounds;
    }

    private Vector3[] TrimRouteBeforeOverlap(Vector3[] proposedRoute, out bool endedBeforeOverlap)
    {
        endedBeforeOverlap = false;
        if (generatedMainRoutes.Count == 0 || proposedRoute.Length < 2)
        {
            return proposedRoute;
        }

        float totalLength = CalculatePathLength(proposedRoute);
        float travelled = 0f;
        var acceptedPoints = new List<Vector3> { proposedRoute[0] };

        for (int segmentIndex = 0; segmentIndex < proposedRoute.Length - 1; segmentIndex++)
        {
            Vector3 start = proposedRoute[segmentIndex];
            Vector3 end = proposedRoute[segmentIndex + 1];
            float segmentLength = Vector3.Distance(start, end);
            float hitProgress = -1f;

            const int samplesPerSegment = 14;
            for (int sample = 1; sample <= samplesPerSegment; sample++)
            {
                float t = sample / (float)samplesPerSegment;
                float distanceAlongRoute = travelled + segmentLength * t;
                if (distanceAlongRoute <= SharedJunctionAllowance
                    || totalLength - distanceAlongRoute <= SharedJunctionAllowance)
                {
                    continue;
                }

                Vector3 samplePoint = Vector3.Lerp(start, end, t);
                if (DistanceToExistingRoutes(samplePoint) < RoadOverlapClearance)
                {
                    hitProgress = t;
                    break;
                }
            }

            if (hitProgress >= 0f)
            {
                float safeDistanceOnSegment = Mathf.Max(0f, segmentLength * hitProgress - RoadEndGap);
                Vector3 safeEnd = start + (end - start).normalized * safeDistanceOnSegment;
                if (Vector3.Distance(acceptedPoints[acceptedPoints.Count - 1], safeEnd) > 1f)
                {
                    acceptedPoints.Add(safeEnd);
                }

                endedBeforeOverlap = acceptedPoints.Count >= 2;
                return endedBeforeOverlap ? acceptedPoints.ToArray() : proposedRoute;
            }

            acceptedPoints.Add(end);
            travelled += segmentLength;
        }

        return proposedRoute;
    }

    private float DistanceToExistingRoutes(Vector3 point)
    {
        float bestDistance = float.MaxValue;
        for (int routeIndex = 0; routeIndex < generatedMainRoutes.Count; routeIndex++)
        {
            Vector3[] route = generatedMainRoutes[routeIndex];
            for (int segmentIndex = 0; segmentIndex < route.Length - 1; segmentIndex++)
            {
                bestDistance = Mathf.Min(
                    bestDistance,
                    DistancePointToSegmentXZ(point, route[segmentIndex], route[segmentIndex + 1]));
            }
        }
        return bestDistance;
    }

    private static float DistancePointToSegmentXZ(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector2 point2D = new Vector2(point.x, point.z);
        Vector2 start2D = new Vector2(start.x, start.z);
        Vector2 end2D = new Vector2(end.x, end.z);
        Vector2 segment = end2D - start2D;
        float lengthSquared = segment.sqrMagnitude;
        if (lengthSquared < 0.0001f)
        {
            return Vector2.Distance(point2D, start2D);
        }

        float t = Mathf.Clamp01(Vector2.Dot(point2D - start2D, segment) / lengthSquared);
        return Vector2.Distance(point2D, start2D + segment * t);
    }

    private void BuildEndpointRoads(Transform parent)
    {
        Vector3 forward = GetRaceDirection();
        Vector3 side = new Vector3(-forward.z, 0f, forward.x);
        Vector3 startIntersection = GetStartIntersection();
        Vector3 finishIntersection = GetFinishIntersection();

        CreateUndividedRoad(
            "Start 100m Single Approach",
            new[] { StartPosition, startIntersection },
            14f,
            parent);
        CreateUndividedRoad(
            "Finish 100m Single Approach",
            new[] { finishIntersection, FinishPosition },
            14f,
            parent);

        Vector3[] startBranchDirections = { forward, side, -side };
        Vector3[] finishBranchDirections = { -forward, side, -side };
        string[] branchNames = { "Straight", "Left", "Right" };

        for (int i = 0; i < branchNames.Length; i++)
        {
            CreateUndividedRoad(
                "Start Intersection " + branchNames[i] + " Branch",
                new[]
                {
                    startIntersection,
                    startIntersection + startBranchDirections[i] * EndpointBranchLength
                },
                14f,
                parent);
            CreateUndividedRoad(
                "Finish Intersection " + branchNames[i] + " Branch",
                new[]
                {
                    finishIntersection,
                    finishIntersection + finishBranchDirections[i] * EndpointBranchLength
                },
                14f,
                parent);
        }

        generatedIntersectionPoints.Add(startIntersection);
        generatedIntersectionPoints.Add(finishIntersection);
    }

    private void ChooseRandomFinish()
    {
        var random = new System.Random(mapSeed);
        float distance = 2000f + (float)random.NextDouble() * 1000f;
        float headingDegrees = 14f + (float)random.NextDouble() * 15f;
        float headingRadians = headingDegrees * Mathf.Deg2Rad;

        FinishPosition = StartPosition + new Vector3(
            Mathf.Sin(headingRadians) * distance,
            0f,
            Mathf.Cos(headingRadians) * distance);
        FinishPosition = new Vector3(
            Mathf.Clamp(FinishPosition.x, -850f, 850f),
            0f,
            Mathf.Clamp(FinishPosition.z, 900f, 2100f));
        FinishDisplacementMetres = Vector3.Distance(StartPosition, FinishPosition);
    }

    private Vector3[] BuildCurvedRouteControls(int routeIndex, float[] lateralOffsets)
    {
        Vector3 forward = GetRaceDirection();
        Vector3 sideways = new Vector3(-forward.z, 0f, forward.x);
        Vector3 routeStart = GetEndpointBranchPosition(true, routeIndex % 3);
        Vector3 routeFinish = GetEndpointBranchPosition(false, routeIndex % 3);
        float[] progress = { 0.15f, 0.31f, 0.49f, 0.67f, 0.84f };
        var controls = new Vector3[7];
        controls[0] = routeStart;
        controls[controls.Length - 1] = routeFinish;

        for (int i = 0; i < lateralOffsets.Length; i++)
        {
            float longitudinalWobble = Mathf.Sin((routeIndex + 1) * (i + 2) * 1.37f) * 75f;
            Vector3 point = Vector3.Lerp(routeStart, routeFinish, progress[i])
                            + sideways * lateralOffsets[i]
                            + forward * longitudinalWobble;
            controls[i + 1] = ClampToMap(point);
        }

        return controls;
    }

    private static Vector3 GetRaceDirection()
    {
        return (FinishPosition - StartPosition).normalized;
    }

    private static Vector3 GetStartIntersection()
    {
        return StartPosition + GetRaceDirection() * EndpointApproachLength;
    }

    private static Vector3 GetFinishIntersection()
    {
        return FinishPosition - GetRaceDirection() * EndpointApproachLength;
    }

    private static Vector3 GetEndpointBranchPosition(bool isStart, int branchIndex)
    {
        Vector3 forward = GetRaceDirection();
        Vector3 side = new Vector3(-forward.z, 0f, forward.x);
        Vector3 intersection = isStart ? GetStartIntersection() : GetFinishIntersection();

        Vector3 direction;
        if (branchIndex == 0)
        {
            direction = isStart ? forward : -forward;
        }
        else
        {
            direction = branchIndex == 1 ? side : -side;
        }

        return intersection + direction * EndpointBranchLength;
    }

    private void BuildMeasuredConnectorStreets(Transform parent)
    {
        float[] requestedLengths = { 200f, 400f, 500f, 550f, 600f };
        float[] progressValues = { 0.22f, 0.34f, 0.46f, 0.58f, 0.70f };

        for (int i = 0; i < requestedLengths.Length; i++)
        {
            Vector3 start = GetPointAtProgress(generatedMainRoutes[0], progressValues[i]);
            Vector3 end = GetPointAtProgress(generatedMainRoutes[i + 1], progressValues[i] + 0.035f);
            Vector3[] connector = BuildConnectorWithTargetLength(
                start,
                end,
                requestedLengths[i],
                i % 2 == 0 ? 1f : -1f);
            generatedIntersectionPoints.Add(start);
            generatedIntersectionPoints.Add(end);

            CreateShortcutRoad(
                "Connector Street " + (i + 1) + " - about " + requestedLengths[i] + "m",
                connector,
                parent);
        }
    }

    private void BuildBlockedRoadDetours(Transform parent)
    {
        int[] blockedRouteIndices = { 2, 5, 8 };
        float[] blockProgress = { 0.43f, 0.55f, 0.64f };

        for (int i = 0; i < blockedRouteIndices.Length; i++)
        {
            Vector3[] route = generatedMainRoutes[blockedRouteIndices[i]];
            Vector3 before = GetPointAtProgress(route, blockProgress[i] - 0.035f);
            Vector3 centre = GetPointAtProgress(route, blockProgress[i]);
            Vector3 after = GetPointAtProgress(route, blockProgress[i] + 0.035f);
            Vector3 direction = (after - before).normalized;
            Vector3 side = new Vector3(-direction.z, 0f, direction.x) * (i % 2 == 0 ? 1f : -1f);

            CreateRoadClosure(
                "Road Closure " + (i + 1),
                centre,
                direction,
                i,
                parent);

            Vector3[] detourControls =
            {
                before,
                ClampToMap(Vector3.Lerp(before, centre, 0.45f) + side * 48f),
                ClampToMap(centre + side * (90f + i * 18f)),
                ClampToMap(Vector3.Lerp(centre, after, 0.55f) + side * 48f),
                after
            };
            Vector3[] detour = SampleCatmullRomPath(detourControls, 6);
            generatedIntersectionPoints.Add(before);
            generatedIntersectionPoints.Add(after);
            CreateShortcutRoad(
                "Construction Detour " + (i % 2 == 0 ? "Left " : "Right ") + (i + 1),
                detour,
                parent);
        }
    }

    private void CreateRoadClosure(
        string closureName,
        Vector3 position,
        Vector3 roadDirection,
        int style,
        Transform parent)
    {
        Transform closure = CreateGroup(closureName, parent);
        closure.position = position;
        closure.rotation = Quaternion.LookRotation(roadDirection, Vector3.up);

        Material containerMaterial = style % 2 == 0 ? finishRed : roadYellow;
        GameObject container = CreateCube(
            style == 1 ? "Construction Equipment Container" : "Blocked Shipping Container",
            Vector3.zero,
            new Vector3(17f, 3.4f, 4.2f),
            containerMaterial,
            closure,
            true,
            true);
        container.transform.localPosition = new Vector3(0f, 1.8f, 0f);

        for (int side = -1; side <= 1; side += 2)
        {
            GameObject barrier = CreateCube(
                "Construction Barrier",
                Vector3.zero,
                new Vector3(6.5f, 1.1f, 0.7f),
                roadWhite,
                closure,
                true,
                true);
            barrier.transform.localPosition = new Vector3(side * 4.6f, 0.65f, -7f);
        }

        for (int coneIndex = -2; coneIndex <= 2; coneIndex++)
        {
            GameObject cone = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cone.name = "Construction Cone";
            cone.transform.SetParent(closure, false);
            cone.transform.localPosition = new Vector3(coneIndex * 2.3f, 0.45f, -10f);
            cone.transform.localScale = new Vector3(0.55f, 0.45f, 0.55f);
            cone.GetComponent<Renderer>().sharedMaterial = roadYellow;
            RemoveCollider(cone);
        }
    }

    private Vector3[] BuildConnectorWithTargetLength(
        Vector3 start,
        Vector3 end,
        float targetLength,
        float bendDirection)
    {
        Vector3 direct = end - start;
        Vector3 sideways = new Vector3(-direct.z, 0f, direct.x).normalized * bendDirection;
        float minimumLength = direct.magnitude;
        float effectiveTarget = Mathf.Max(targetLength, minimumLength * 1.06f);
        float lowBend = 0f;
        float highBend = effectiveTarget;
        Vector3[] bestPath = { start, end };

        for (int iteration = 0; iteration < 10; iteration++)
        {
            float bend = (lowBend + highBend) * 0.5f;
            Vector3[] controls =
            {
                start,
                Vector3.Lerp(start, end, 0.30f) + sideways * bend,
                Vector3.Lerp(start, end, 0.70f) + sideways * bend,
                end
            };
            Vector3[] candidate = SampleCatmullRomPath(controls, 6);
            float candidateLength = CalculatePathLength(candidate);
            bestPath = candidate;

            if (candidateLength < effectiveTarget)
            {
                lowBend = bend;
            }
            else
            {
                highBend = bend;
            }
        }

        return bestPath;
    }

    private static Vector3[] SampleCatmullRomPath(Vector3[] controls, int samplesPerSection)
    {
        var points = new List<Vector3>();

        for (int section = 0; section < controls.Length - 1; section++)
        {
            Vector3 p0 = controls[Mathf.Max(section - 1, 0)];
            Vector3 p1 = controls[section];
            Vector3 p2 = controls[section + 1];
            Vector3 p3 = controls[Mathf.Min(section + 2, controls.Length - 1)];

            for (int sample = 0; sample < samplesPerSection; sample++)
            {
                float t = sample / (float)samplesPerSection;
                float t2 = t * t;
                float t3 = t2 * t;
                Vector3 point = 0.5f * (
                    2f * p1
                    + (-p0 + p2) * t
                    + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                    + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                points.Add(ClampToMap(point));
            }
        }

        points.Add(ClampToMap(controls[controls.Length - 1]));
        return points.ToArray();
    }

    private static Vector3 GetPointAtProgress(Vector3[] path, float progress)
    {
        float pathLength = CalculatePathLength(path);
        float targetDistance = Mathf.Clamp01(progress) * pathLength;
        float travelled = 0f;

        for (int i = 0; i < path.Length - 1; i++)
        {
            float segmentLength = Vector3.Distance(path[i], path[i + 1]);
            if (travelled + segmentLength >= targetDistance)
            {
                float segmentProgress = (targetDistance - travelled) / Mathf.Max(segmentLength, 0.001f);
                return Vector3.Lerp(path[i], path[i + 1], segmentProgress);
            }
            travelled += segmentLength;
        }

        return path[path.Length - 1];
    }

    private static float CalculatePathLength(Vector3[] path)
    {
        float length = 0f;
        for (int i = 0; i < path.Length - 1; i++)
        {
            length += Vector3.Distance(path[i], path[i + 1]);
        }
        return length;
    }

    private static Vector3 ClampToMap(Vector3 point)
    {
        return new Vector3(
            Mathf.Clamp(point.x, -940f, 940f),
            0f,
            Mathf.Clamp(point.z, -2400f, 2400f));
    }

    private void AddRoadClearanceRoute(Vector3[] points, float halfWidth)
    {
        if (points == null || points.Length < 2)
        {
            return;
        }

        generatedRoadClearanceRoutes.Add(
            new RoadClearanceRoute(points, Mathf.Max(halfWidth, 1f)));
    }

    private float DefaultRoadHalfWidth()
    {
        return mainRoadWidth * roadWidthMultiplier * 0.5f
               + roadBoundaryWidth;
    }

    private void CreateUndividedRoad(
        string roadName,
        Vector3[] points,
        float width,
        Transform parent,
        HashSet<int> openBoundaryAtPointIndices = null)
    {
        width *= roadWidthMultiplier;
        AddRoadClearanceRoute(points, width * 0.5f + roadBoundaryWidth);
        Transform road = CreateGroup(roadName, parent);

        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector3 start = points[i];
            Vector3 end = points[i + 1];
            CreateRoadSegment(start, end, width, asphalt, road);
            CreateRoadSurfaceWear(start, end, width, i, road, false);
            CreateEdgeLines(start, end, width, road);
            CreateRoadBoundaries(
                start,
                end,
                width,
                road,
                i == 0
                    || (openBoundaryAtPointIndices != null
                        && openBoundaryAtPointIndices.Contains(i))
                    ? GetBoundaryOpening(i == 0)
                    : 0f,
                i == points.Length - 2
                    || (openBoundaryAtPointIndices != null
                        && openBoundaryAtPointIndices.Contains(i + 1))
                    ? GetBoundaryOpening(i == points.Length - 2)
                    : 0f);
            CreateDashedLine(start, end, 0f, roadYellow, road, 8f, 18f);
            if (i % 8 == 4)
            {
                CreateTrafficArrows(start, end, width * 0.25f, road);
            }
        }
    }

    private void CreateFlyoverRoad(
        string roadName,
        Vector3[] points,
        float width,
        Transform parent)
    {
        width *= roadWidthMultiplier;
        AddRoadClearanceRoute(points, width * 0.5f + roadBoundaryWidth);
        Transform road = CreateGroup(roadName, parent);

        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector3 start = points[i];
            Vector3 end = points[i + 1];
            CreateElevatedRoadSegment(start, end, width, road);
            CreateRoadSurfaceWear(start, end, width, i, road, false);
            CreateElevatedRoadLines(start, end, width, road);
            CreateElevatedRoadBoundaries(
                start,
                end,
                width,
                road,
                i == 0 ? BoundaryRouteEndOpening : 0f,
                i == points.Length - 2 ? BoundaryRouteEndOpening : 0f);

            if (i > 0 && i < points.Length - 2 && i % 2 == 0)
            {
                CreateFlyoverSupport(points[i], width, road);
            }
        }
    }

    private void CreateElevatedRoadSegment(
        Vector3 start,
        Vector3 end,
        float width,
        Transform parent)
    {
        Vector3 delta = end - start;
        Vector3 midpoint =
            (start + end) * 0.5f + Vector3.up * (RoadY + RoadThickness * 0.5f);
        GameObject segment = CreateCube(
            "Flyover Road Segment",
            midpoint,
            new Vector3(width, RoadThickness, delta.magnitude + width * 0.6f),
            asphalt,
            parent,
            true);
        segment.transform.rotation =
            Quaternion.LookRotation(delta.normalized, Vector3.up);
        ApplyRoadTextureTiling(segment, width, delta.magnitude);
    }

    private void CreateElevatedRoadLines(
        Vector3 start,
        Vector3 end,
        float width,
        Transform parent)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left =
            new Vector3(-direction.z, 0f, direction.x).normalized;
        float edgeOffset = width * 0.5f - 0.45f;
        CreateElevatedSolidLine(
            start + left * edgeOffset,
            end + left * edgeOffset,
            roadWhite,
            parent);
        CreateElevatedSolidLine(
            start - left * edgeOffset,
            end - left * edgeOffset,
            roadWhite,
            parent);

        float length = Vector3.Distance(start, end);
        const float dashLength = 8f;
        const float spacing = 18f;
        for (float distance = spacing * 0.5f;
             distance < length - dashLength;
             distance += spacing)
        {
            Vector3 dashStart = start + direction * distance;
            Vector3 dashEnd = dashStart + direction * dashLength;
            CreateElevatedSolidLine(
                dashStart,
                dashEnd,
                roadYellow,
                parent);
        }
    }

    private void CreateElevatedSolidLine(
        Vector3 start,
        Vector3 end,
        Material material,
        Transform parent)
    {
        Vector3 delta = end - start;
        GameObject line = CreateCube(
            "Flyover Road Line",
            (start + end) * 0.5f + Vector3.up * (RoadY + 0.16f),
            new Vector3(0.32f, 0.025f, delta.magnitude),
            material,
            parent,
            false);
        line.transform.rotation =
            Quaternion.LookRotation(delta.normalized, Vector3.up);
    }

    private void CreateElevatedRoadBoundaries(
        Vector3 start,
        Vector3 end,
        float width,
        Transform parent,
        float startOpening,
        float endOpening)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left =
            new Vector3(-direction.z, 0f, direction.x).normalized;
        float offset = GetRoadBoundaryOffset(width);
        CreateElevatedRoadBoundary(
            start + left * offset,
            end + left * offset,
            parent,
            startOpening,
            endOpening);
        CreateElevatedRoadBoundary(
            start - left * offset,
            end - left * offset,
            parent,
            startOpening,
            endOpening);
    }

    private void CreateElevatedRoadBoundary(
        Vector3 start,
        Vector3 end,
        Transform parent,
        float startOpening,
        float endOpening)
    {
        Vector3 fullDelta = end - start;
        Vector3 direction = fullDelta.normalized;
        float usableLength =
            fullDelta.magnitude - startOpening - endOpening;
        if (usableLength <= 0.5f)
        {
            return;
        }

        Vector3 boundaryStart = start + direction * startOpening;
        Vector3 boundaryEnd = end - direction * endOpening;
        Vector3 delta = boundaryEnd - boundaryStart;
        GameObject boundary = CreateCube(
            "Flyover Safety Boundary",
            (boundaryStart + boundaryEnd) * 0.5f
                + Vector3.up * (RoadY + roadBoundaryHeight * 0.5f),
            new Vector3(
                roadBoundaryWidth,
                roadBoundaryHeight,
                delta.magnitude + 0.8f),
            roadBoundary,
            parent,
            true);
        boundary.transform.rotation =
            Quaternion.LookRotation(delta.normalized, Vector3.up);
    }

    private void CreateFlyoverSupport(
        Vector3 deckPoint,
        float roadWidth,
        Transform parent)
    {
        float supportHeight = deckPoint.y;
        if (supportHeight < 2.5f)
        {
            return;
        }

        CreateCube(
            "Flyover Support",
            new Vector3(deckPoint.x, supportHeight * 0.5f, deckPoint.z),
            new Vector3(
                Mathf.Min(roadWidth * 0.62f, 10f),
                supportHeight,
                2.2f),
            concrete,
            parent,
            true);
    }

    private void CreateDividedRoad(string roadName, Vector3[] points, Transform parent)
    {
        const float carriagewayWidth = 14.5f;
        const float medianWidth = 4.5f;
        const float carriagewayOffset = 9.5f;
        const float outsideEdgeOffset = 16.75f;
        AddRoadClearanceRoute(points, outsideEdgeOffset + roadBoundaryWidth);
        Transform road = CreateGroup(roadName, parent);

        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector3 start = points[i];
            Vector3 end = points[i + 1];
            Vector3 direction = (end - start).normalized;
            Vector3 left = new Vector3(-direction.z, 0f, direction.x);

            CreateRoadSegment(
                start + left * carriagewayOffset,
                end + left * carriagewayOffset,
                carriagewayWidth,
                asphalt,
                road);
            CreateRoadSegment(
                start - left * carriagewayOffset,
                end - left * carriagewayOffset,
                carriagewayWidth,
                asphalt,
                road);
            CreateRoadSegment(start, end, medianWidth, concrete, road, 0.22f);

            CreateDashedLine(
                start + left * carriagewayOffset,
                end + left * carriagewayOffset,
                0f,
                roadWhite,
                road,
                8f,
                18f);
            CreateDashedLine(
                start - left * carriagewayOffset,
                end - left * carriagewayOffset,
                0f,
                roadWhite,
                road,
                8f,
                18f);

            CreateSolidLine(start + left * 16.2f, end + left * 16.2f, roadWhite, road);
            CreateSolidLine(start - left * 16.2f, end - left * 16.2f, roadWhite, road);
            float startOpening = i == 0 ? BoundaryRouteEndOpening : 0f;
            float endOpening =
                i == points.Length - 2 ? BoundaryRouteEndOpening : 0f;
            CreateRoadBoundary(
                start + left * outsideEdgeOffset,
                end + left * outsideEdgeOffset,
                road,
                startOpening,
                endOpening);
            CreateRoadBoundary(
                start - left * outsideEdgeOffset,
                end - left * outsideEdgeOffset,
                road,
                startOpening,
                endOpening);

            // Left-hand traffic: forward traffic occupies the left carriageway,
            // while return traffic occupies its own left side in reverse.
            if (i % 8 == 4)
            {
                CreateDirectionalArrow(
                    Vector3.Lerp(start, end, 0.48f) + left * (carriagewayOffset + 2.5f),
                    direction,
                    road);
                CreateDirectionalArrow(
                    Vector3.Lerp(start, end, 0.58f) - left * (carriagewayOffset + 2.5f),
                    -direction,
                    road);
            }
        }
    }

    private void CreateShortcutRoad(string roadName, Vector3[] points, Transform parent)
    {
        const float shortcutWidth = 10.8f;
        AddRoadClearanceRoute(points, shortcutWidth * 0.5f + roadBoundaryWidth);
        Transform road = CreateGroup(roadName, parent);
        for (int i = 0; i < points.Length - 1; i++)
        {
            CreateRoadSegment(points[i], points[i + 1], shortcutWidth, fadedAsphalt, road);
            CreateRoadSurfaceWear(points[i], points[i + 1], shortcutWidth, i, road, true);
            CreateEdgeLines(points[i], points[i + 1], shortcutWidth, roadWhite, road, 0.15f);
            CreateRoadBoundaries(
                points[i],
                points[i + 1],
                shortcutWidth,
                road,
                i == 0 ? BoundaryRouteEndOpening : 0f,
                i == points.Length - 2 ? BoundaryRouteEndOpening : 0f);
        }
    }

    private void CreateRoadBoundaries(
        Vector3 start,
        Vector3 end,
        float roadWidth,
        Transform parent,
        float startOpening = 0f,
        float endOpening = 0f)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left = new Vector3(-direction.z, 0f, direction.x);
        float offset = GetRoadBoundaryOffset(roadWidth);
        CreateRoadBoundary(start + left * offset, end + left * offset, parent, startOpening, endOpening);
        CreateRoadBoundary(start - left * offset, end - left * offset, parent, startOpening, endOpening);
    }

    private float GetRoadBoundaryOffset(float roadWidth)
    {
        return roadWidth * 0.5f
               + roadBoundaryWidth * 0.5f
               + RoadBoundaryEdgeClearance;
    }

    private static float GetBoundaryOpening(bool routeEnd)
    {
        return routeEnd ? BoundaryRouteEndOpening : BoundaryJunctionOpening;
    }

    private void CreateRoadBoundary(
        Vector3 start,
        Vector3 end,
        Transform parent,
        float startOpening = 0f,
        float endOpening = 0f)
    {
        int boundaryIndex = manualBoundarySequence++;
        int boundaryNumber = boundaryIndex + 1;
        if (boundaryNumber == 10
            || boundaryNumber == 35
            || boundaryNumber == 42)
        {
            return;
        }

        if (keepExistingManualBoundaryLayout)
        {
            return;
        }

        Vector3 fullDelta = end - start;
        Vector3 direction = fullDelta.normalized;
        float usableLength = fullDelta.magnitude - startOpening - endOpening;
        if (usableLength <= 0.5f)
        {
            return;
        }

        Transform manualRoot = GetOrCreateManualBoundaryRoot();
        string boundaryName =
            "Road Safety Boundary " + boundaryNumber.ToString("000");
        if (manualRoot.Find(boundaryName) != null)
        {
            return;
        }

        Vector3 boundaryStart = start + direction * startOpening;
        Vector3 boundaryEnd = end - direction * endOpening;
        Vector3 delta = boundaryEnd - boundaryStart;
        Vector3 centre = (boundaryStart + boundaryEnd) * 0.5f;
        centre.y = RoadY + roadBoundaryHeight * 0.5f;

        GameObject boundary = CreateCube(
            boundaryName,
            centre,
            new Vector3(
                roadBoundaryWidth,
                roadBoundaryHeight,
                boundaryNumber == 3
                    ? 366.7999f
                    : boundaryNumber == 5
                        ? Boundary005PartLength
                        : boundaryNumber == 6
                        ? 700.8f
                        : boundaryNumber == 88
                            ? 300.8f
                            : boundaryNumber == 128
                                ? 304.8f
                                : delta.magnitude + 0.8f),
            roadBoundary,
            manualRoot,
            true);
        boundary.transform.rotation =
            Quaternion.LookRotation(delta.normalized, Vector3.up);
        if (boundaryNumber == 5)
        {
            EnsureBoundary005Split(manualRoot);
        }
    }

    private void CreateRoadEndClosure(
        string roadName,
        Vector3[] path,
        float roadWidth,
        Transform parent)
    {
        if (path.Length < 2)
        {
            return;
        }

        Vector3 end = path[path.Length - 1];
        Vector3 direction = (end - path[path.Length - 2]).normalized;
        GameObject closure = CreateCube(
            roadName + " - End Before Overlap",
            end + Vector3.up * (roadBoundaryHeight * 0.5f + RoadY),
            new Vector3(roadWidth + roadBoundaryWidth, roadBoundaryHeight, roadBoundaryWidth),
            roadBoundary,
            parent,
            true);
        closure.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
    }

    private void BuildRandomConstructionProps(Transform parent)
    {
        GameObject conePrefab = trafficConePrefab != null
            ? trafficConePrefab
            : Resources.Load<GameObject>("roadcone");
        GameObject signPrefab = roadClosedSignPrefab != null
            ? roadClosedSignPrefab
            : Resources.Load<GameObject>("RoadClosed");

        if (conePrefab == null && signPrefab == null)
        {
            return;
        }

        var random = new System.Random(mapSeed + 1907);
        for (int routeIndex = 0; routeIndex < generatedMainRoutes.Count; routeIndex++)
        {
            Vector3[] route = generatedMainRoutes[routeIndex];
            int clusterCount = 2 + random.Next(0, 2);
            bool dividedRoad = routeIndex == 2 || routeIndex == 6 || routeIndex == 9;
            float roadHalfWidth = dividedRoad
                ? 15.8f
                : (13f + routeIndex % 3) * roadWidthMultiplier * 0.5f;

            for (int clusterIndex = 0; clusterIndex < clusterCount; clusterIndex++)
            {
                float progress = 0.12f + (float)random.NextDouble() * 0.76f;
                Vector3 centre = GetPointAtProgress(route, progress);
                Vector3 direction = GetDirectionAtProgress(route, progress);
                Vector3 left = new Vector3(-direction.z, 0f, direction.x);
                float side = random.Next(0, 2) == 0 ? -1f : 1f;
                int coneCount = 3 + random.Next(0, 3);

                if (conePrefab != null)
                {
                    for (int coneIndex = 0; coneIndex < coneCount; coneIndex++)
                    {
                        float longitudinalOffset = (coneIndex - (coneCount - 1) * 0.5f) * 3.1f;
                        float taper = coneIndex * 0.45f;
                        Vector3 conePosition = centre
                                               + direction * longitudinalOffset
                                               + left * side * (roadHalfWidth - 2.2f - taper);
                        PlaceConstructionModel(
                            conePrefab,
                            "Traffic Cone",
                            conePosition,
                            Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f),
                            1.05f,
                            parent);
                    }
                }

                if (signPrefab != null && (clusterIndex == 0 || random.NextDouble() > 0.45))
                {
                    Vector3 signPosition = centre
                                           - direction * (coneCount * 1.8f + 2f)
                                           + left * side * (roadHalfWidth - 1.6f);
                    Quaternion signRotation = Quaternion.LookRotation(-direction, Vector3.up);
                    PlaceConstructionModel(
                        signPrefab,
                        "Road Closed Construction Sign",
                        signPosition,
                        signRotation,
                        2.25f,
                        parent);
                }
            }
        }
    }

    private void CreateRoadSurfaceWear(
        Vector3 start,
        Vector3 end,
        float roadWidth,
        int detailIndex,
        Transform parent,
        bool shortcutRoad)
    {
        Vector3 delta = end - start;
        float length = delta.magnitude;
        if (length < 12f)
        {
            return;
        }

        Vector3 direction = delta.normalized;
        Vector3 horizontalDirection = new Vector3(delta.x, 0f, delta.z);
        if (horizontalDirection.sqrMagnitude < 0.001f)
        {
            horizontalDirection = Vector3.forward;
        }
        horizontalDirection.Normalize();
        Vector3 left = new Vector3(-horizontalDirection.z, 0f, horizontalDirection.x);
        bool elevated = Mathf.Max(start.y, end.y) > 1f;
        int seed = Mathf.Abs(
            Mathf.RoundToInt(start.x * 13.7f + start.z * 19.1f
                             + end.x * 7.3f + end.z * 5.9f))
                   + mapSeed
                   + detailIndex * 97;
        var random = new System.Random(seed);

        if (!elevated && shoulderDust != null)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 shoulderCentre =
                    (start + end) * 0.5f
                    + left * side * (roadWidth * 0.5f + 0.72f)
                    + Vector3.up * (RoadY + 0.171f);
                CreateRoadDetailCube(
                    "Dusty Asphalt Shoulder",
                    shoulderCentre,
                    direction,
                    new Vector3(1.3f, 0.018f, length * 0.96f),
                    shoulderDust,
                    parent,
                    0f);
            }
        }

        int patchCount = shortcutRoad ? 3 : 2;
        for (int i = 0; i < patchCount; i++)
        {
            float progress = (i + 1f) / (patchCount + 1f);
            progress += ((float)random.NextDouble() - 0.5f) * 0.12f;
            float lateral =
                ((float)random.NextDouble() - 0.5f) * roadWidth * 0.48f;
            Vector3 basePoint = Vector3.Lerp(start, end, Mathf.Clamp01(progress));
            Vector3 centre =
                basePoint
                + left * lateral
                + Vector3.up * (RoadY + 0.19f);
            CreateRoadDetailCube(
                "Irregular Asphalt Patch",
                centre,
                direction,
                new Vector3(
                    2.2f + (float)random.NextDouble() * 2.8f,
                    0.02f,
                    5f + (float)random.NextDouble() * 8f),
                asphaltPatch,
                parent,
                ((float)random.NextDouble() - 0.5f) * 22f);
        }

        int crackCount = shortcutRoad ? 4 : 3;
        for (int i = 0; i < crackCount; i++)
        {
            float progress = (i + 0.55f) / crackCount;
            progress += ((float)random.NextDouble() - 0.5f) * 0.1f;
            float lateral =
                ((float)random.NextDouble() - 0.5f) * roadWidth * 0.55f;
            Vector3 basePoint = Vector3.Lerp(start, end, Mathf.Clamp01(progress));
            Vector3 centre =
                basePoint
                + left * lateral
                + Vector3.up * (RoadY + 0.205f);
            CreateRoadDetailCube(
                "Fine Road Crack",
                centre,
                direction,
                new Vector3(
                    0.12f,
                    0.018f,
                    2.4f + (float)random.NextDouble() * 4.4f),
                roadCrack,
                parent,
                58f + ((float)random.NextDouble() - 0.5f) * 44f);
        }
    }

    private static GameObject CreateRoadDetailCube(
        string objectName,
        Vector3 centre,
        Vector3 direction,
        Vector3 scale,
        Material material,
        Transform parent,
        float yawOffsetDegrees)
    {
        if (material == null)
        {
            return null;
        }

        GameObject detail = CreateCube(
            objectName,
            centre,
            scale,
            material,
            parent,
            false);
        detail.transform.rotation =
            Quaternion.LookRotation(direction.normalized, Vector3.up)
            * Quaternion.Euler(0f, yawOffsetDegrees, 0f);
        return detail;
    }

    private static void PlaceConstructionModel(
        GameObject prefab,
        string objectName,
        Vector3 groundPosition,
        Quaternion rotation,
        float targetHeight,
        Transform parent)
    {
        GameObject instance = Instantiate(prefab, parent);
        instance.name = objectName;
        instance.transform.position = groundPosition;
        instance.transform.rotation = rotation;

        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
        {
            return;
        }

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }

        float scale = targetHeight / Mathf.Max(bounds.size.y, 0.001f);
        instance.transform.localScale *= scale;

        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }
        instance.transform.position += Vector3.up * (RoadY + RoadThickness - bounds.min.y);
    }

    private void CreateRoadSegment(
        Vector3 start,
        Vector3 end,
        float width,
        Material material,
        Transform parent,
        float height = RoadThickness)
    {
        Vector3 delta = end - start;
        float length = delta.magnitude;
        Vector3 midpoint = (start + end) * 0.5f;
        midpoint.y = RoadY + height * 0.5f;

        GameObject segment = CreateCube(
            "Road Segment",
            midpoint,
            new Vector3(width, height, length + width * 0.6f),
            material,
            parent,
            true);
        segment.transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
        ApplyRoadTextureTiling(segment, width, length);
    }

    private static void ApplyRoadTextureTiling(
        GameObject segment,
        float roadWidth,
        float roadLength)
    {
        if (segment == null)
        {
            return;
        }

        Renderer renderer = segment.GetComponent<Renderer>();
        if (renderer == null || renderer.sharedMaterial == null)
        {
            return;
        }

        var propertyBlock = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetVector(
            "_BaseMap_ST",
            new Vector4(
                Mathf.Max(1f, roadWidth / AsphaltTextureWorldScale),
                Mathf.Max(1f, roadLength / AsphaltTextureWorldScale),
                0f,
                0f));
        propertyBlock.SetVector(
            "_MainTex_ST",
            new Vector4(
                Mathf.Max(1f, roadWidth / AsphaltTextureWorldScale),
                Mathf.Max(1f, roadLength / AsphaltTextureWorldScale),
                0f,
                0f));
        renderer.SetPropertyBlock(propertyBlock);
    }

    private void CreateEdgeLines(
        Vector3 start,
        Vector3 end,
        float roadWidth,
        Transform parent)
    {
        CreateEdgeLines(start, end, roadWidth, roadWhite, parent, 0.32f);
    }

    private void CreateEdgeLines(
        Vector3 start,
        Vector3 end,
        float roadWidth,
        Material material,
        Transform parent,
        float alphaWidth)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left = new Vector3(-direction.z, 0f, direction.x);
        float offset = roadWidth * 0.5f - 0.45f;
        CreateSolidLine(start + left * offset, end + left * offset, material, parent, alphaWidth);
        CreateSolidLine(start - left * offset, end - left * offset, material, parent, alphaWidth);
    }

    private void CreateSolidLine(
        Vector3 start,
        Vector3 end,
        Material material,
        Transform parent,
        float width = 0.32f)
    {
        Vector3 delta = end - start;
        GameObject line = CreateCube(
            "Solid Road Line",
            (start + end) * 0.5f + Vector3.up * (RoadY + 0.16f),
            new Vector3(width, 0.025f, delta.magnitude),
            material,
            parent,
            false);
        line.transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
    }

    private void CreateDashedLine(
        Vector3 start,
        Vector3 end,
        float sideOffset,
        Material material,
        Transform parent,
        float dashLength,
        float spacing)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left = new Vector3(-direction.z, 0f, direction.x);
        float length = Vector3.Distance(start, end);

        for (float distance = spacing * 0.5f; distance < length - dashLength; distance += spacing)
        {
            Vector3 centre = start + direction * (distance + dashLength * 0.5f) + left * sideOffset;
            GameObject dash = CreateCube(
                "Dashed Road Line",
                centre + Vector3.up * (RoadY + 0.16f),
                new Vector3(0.32f, 0.025f, dashLength),
                material,
                parent,
                false);
            dash.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }

    private void CreateTrafficArrows(Vector3 start, Vector3 end, float laneOffset, Transform parent)
    {
        Vector3 direction = (end - start).normalized;
        Vector3 left = new Vector3(-direction.z, 0f, direction.x);
        CreateDirectionalArrow(Vector3.Lerp(start, end, 0.43f) + left * laneOffset, direction, parent);
        CreateDirectionalArrow(Vector3.Lerp(start, end, 0.57f) - left * laneOffset, -direction, parent);
    }

    private void CreateDirectionalArrow(Vector3 position, Vector3 direction, Transform parent)
    {
        Transform arrow = CreateGroup("Left Traffic Direction Arrow", parent);
        arrow.position = position + Vector3.up * (RoadY + 0.18f);
        arrow.rotation = Quaternion.LookRotation(direction, Vector3.up);

        CreateCube(
            "Arrow Shaft",
            arrow.position,
            new Vector3(0.55f, 0.03f, 5f),
            roadWhite,
            arrow,
            false,
            true).transform.localPosition = new Vector3(0f, 0f, -0.5f);

        GameObject leftHead = CreateCube(
            "Arrow Head",
            arrow.position,
            new Vector3(0.5f, 0.03f, 3f),
            roadWhite,
            arrow,
            false,
            true);
        leftHead.transform.localPosition = new Vector3(-1f, 0f, 2f);
        leftHead.transform.localRotation = Quaternion.Euler(0f, -42f, 0f);

        GameObject rightHead = CreateCube(
            "Arrow Head",
            arrow.position,
            new Vector3(0.5f, 0.03f, 3f),
            roadWhite,
            arrow,
            false,
            true);
        rightHead.transform.localPosition = new Vector3(1f, 0f, 2f);
        rightHead.transform.localRotation = Quaternion.Euler(0f, 42f, 0f);
    }

    private void BuildIntersections(Transform parent)
    {
        for (int i = 0; i < generatedIntersectionPoints.Count; i++)
        {
            Vector3 position = generatedIntersectionPoints[i] + Vector3.up * (RoadY + 0.08f);
            Vector3 direction = GetNearestRoadDirection(generatedIntersectionPoints[i]);
            Vector3 left = new Vector3(-direction.z, 0f, direction.x);
            GameObject pad = CreateCube(
                "Intersection " + (i + 1),
                position,
                new Vector3(38f, 0.10f, 38f),
                asphalt,
                parent,
                true);
            pad.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            ApplyRoadTextureTiling(pad, 38f, 38f);

            for (int side = -1; side <= 1; side += 2)
            {
                for (int stripe = -2; stripe <= 2; stripe++)
                {
                    GameObject crosswalkStripe = CreateCube(
                        "Crosswalk Stripe",
                        position
                        + direction * side * 9.2f
                        + left * stripe * 2.4f
                        + Vector3.up * 0.07f,
                        new Vector3(1.1f, 0.025f, 4f),
                        roadWhite,
                        parent,
                        false);
                    crosswalkStripe.transform.rotation =
                        Quaternion.LookRotation(direction, Vector3.up);
                }
            }
        }

        if (generatedIntersectionPoints.Count > 0)
        {
            CreateIntersectionOneRoadClosedBoard(
                generatedIntersectionPoints[0],
                parent);
        }
    }

    private Vector3 GetNearestRoadDirection(Vector3 point)
    {
        float bestDistance = float.MaxValue;
        Vector3 bestDirection = GetRaceDirection();
        for (int routeIndex = 0; routeIndex < generatedMainRoutes.Count; routeIndex++)
        {
            Vector3[] route = generatedMainRoutes[routeIndex];
            for (int segmentIndex = 0; segmentIndex < route.Length - 1; segmentIndex++)
            {
                float distance = DistancePointToSegmentXZ(
                    point,
                    route[segmentIndex],
                    route[segmentIndex + 1]);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    Vector3 direction =
                        route[segmentIndex + 1] - route[segmentIndex];
                    direction.y = 0f;
                    if (direction.sqrMagnitude > 0.001f)
                    {
                        bestDirection = direction.normalized;
                    }
                }
            }
        }
        return bestDirection;
    }

    private void EnsureIntersectionOneRoadClosedBoard()
    {
        Transform intersections = generatedRoot.Find("Intersections");
        if (intersections == null)
        {
            intersections = CreateGroup("Intersections", generatedRoot);
        }
        Transform existingBoard =
            intersections.Find(IntersectionOneRoadClosedBoardName);
        if (existingBoard != null)
        {
            bool changed = EnsureRoadClosedBoardCones(existingBoard);
            changed |= EnsureRoadClosedBoardSolidPhysics(existingBoard);
            if (changed)
            {
#if UNITY_EDITOR
                if (gameObject.scene.IsValid())
                {
                    EditorSceneManager.MarkSceneDirty(gameObject.scene);
                }
#endif
            }
            return;
        }

        Vector3 intersectionOne =
            StartPosition + GetRaceDirection() * curvedRoadEntryDistance;
        CreateIntersectionOneRoadClosedBoard(intersectionOne, intersections);

#if UNITY_EDITOR
        if (gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    private void CreateIntersectionOneRoadClosedBoard(
        Vector3 intersectionPosition,
        Transform parent)
    {
        Vector3 roadDirection = GetRaceDirection();
        Transform board = CreateGroup(
            IntersectionOneRoadClosedBoardName,
            parent);
        board.position = intersectionPosition + roadDirection * 24f;
        board.rotation = Quaternion.LookRotation(roadDirection, Vector3.up);

        Material boardRed = CreateMaterial(
            "Road Closed Board Red",
            new Color(0.82f, 0.035f, 0.025f),
            0.2f);
        Material boardYellow = CreateMaterial(
            "Road Closed Board Yellow",
            new Color(1f, 0.68f, 0.02f),
            0.15f);
        Material boardWhite = CreateMaterial(
            "Road Closed Board White",
            new Color(0.96f, 0.96f, 0.92f),
            0.12f);

        GameObject panel = CreateCube(
            "Red Road Closed Panel",
            Vector3.zero,
            new Vector3(11f, 2.8f, 0.42f),
            boardRed,
            board,
            true,
            true);
        panel.transform.localPosition = new Vector3(0f, 3.15f, 0f);

        for (int side = -1; side <= 1; side += 2)
        {
            GameObject post = CreateCube(
                "Yellow Support Post",
                Vector3.zero,
                new Vector3(0.32f, 2.1f, 0.32f),
                boardYellow,
                board,
                true,
                true);
            post.transform.localPosition = new Vector3(side * 4.35f, 1.2f, 0f);

            GameObject foot = CreateCube(
                "Yellow Support Foot",
                Vector3.zero,
                new Vector3(2.1f, 0.24f, 0.8f),
                boardYellow,
                board,
                true,
                true);
            foot.transform.localPosition = new Vector3(side * 4.35f, 0.16f, 0f);
        }

        CreateBoardBorderPiece(
            new Vector3(0f, 4.37f, -0.23f),
            new Vector3(10.3f, 0.14f, 0.06f),
            boardWhite,
            board);
        CreateBoardBorderPiece(
            new Vector3(0f, 1.93f, -0.23f),
            new Vector3(10.3f, 0.14f, 0.06f),
            boardWhite,
            board);
        CreateBoardBorderPiece(
            new Vector3(-5.08f, 3.15f, -0.23f),
            new Vector3(0.14f, 2.55f, 0.06f),
            boardWhite,
            board);
        CreateBoardBorderPiece(
            new Vector3(5.08f, 3.15f, -0.23f),
            new Vector3(0.14f, 2.55f, 0.06f),
            boardWhite,
            board);

        GameObject textObject = new GameObject("ROAD CLOSED Text");
        textObject.transform.SetParent(board, false);
        textObject.transform.localPosition = new Vector3(0f, 3.15f, -0.25f);
        TextMesh text = textObject.AddComponent<TextMesh>();
        text.text = "ROAD CLOSED";
        text.fontSize = 96;
        text.characterSize = 0.42f;
        text.fontStyle = FontStyle.Bold;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.color = Color.white;

        EnsureRoadClosedBoardCones(board);
        EnsureRoadClosedBoardSolidPhysics(board);
    }

    private bool EnsureRoadClosedBoardCones(Transform board)
    {
        if (board.Find(RoadClosedBoardConesName) != null)
        {
            return false;
        }

        Transform cones = CreateGroup(RoadClosedBoardConesName, board);
        Material coneOrange = CreateMaterial(
            "Traffic Cone Orange",
            new Color(1f, 0.22f, 0.015f),
            0.18f);
        Material coneWhite = CreateMaterial(
            "Traffic Cone Reflective White",
            new Color(1f, 0.96f, 0.82f),
            0.28f);
        Material coneBase = CreateMaterial(
            "Traffic Cone Black Base",
            new Color(0.035f, 0.04f, 0.045f),
            0.08f);

        const int coneCount = 7;
        const float spacing = 1.75f;
        for (int i = 0; i < coneCount; i++)
        {
            float x = (i - (coneCount - 1) * 0.5f) * spacing;
            float z = -6f - Mathf.Abs(x) * 0.08f;
            CreateColoredTrafficCone(
                new Vector3(x, RoadY + RoadThickness, z),
                coneOrange,
                coneWhite,
                coneBase,
                cones);
        }

        return true;
    }

    private bool EnsureRoadClosedBoardSolidPhysics(Transform board)
    {
        bool changed = ConfigureFixedObstacleRigidbody(board.gameObject);

        const string blockerName = "Full Width Solid Road Blocker";
        Transform blocker = board.Find(blockerName);
        if (blocker == null)
        {
            GameObject blockerObject = new GameObject(blockerName);
            blocker = blockerObject.transform;
            blocker.SetParent(board, false);
            blocker.localPosition = new Vector3(0f, 1.25f, 0f);

            BoxCollider blockerCollider =
                blockerObject.AddComponent<BoxCollider>();
            blockerCollider.center = Vector3.zero;
            blockerCollider.size = new Vector3(
                mainRoadWidth * roadWidthMultiplier + 1.5f,
                2.5f,
                1f);
            blockerCollider.isTrigger = false;
            changed = true;
        }
        else
        {
            BoxCollider blockerCollider =
                blocker.GetComponent<BoxCollider>();
            if (blockerCollider == null)
            {
                blockerCollider = blocker.gameObject.AddComponent<BoxCollider>();
                changed = true;
            }
            blockerCollider.center = Vector3.zero;
            blockerCollider.size = new Vector3(
                mainRoadWidth * roadWidthMultiplier + 1.5f,
                2.5f,
                1f);
            blockerCollider.isTrigger = false;
        }

        Transform cones = board.Find(RoadClosedBoardConesName);
        if (cones == null)
        {
            return changed;
        }

        foreach (Transform cone in cones)
        {
            changed |= ConfigureFixedObstacleRigidbody(cone.gameObject);
            BoxCollider coneCollider = cone.GetComponent<BoxCollider>();
            if (coneCollider == null)
            {
                coneCollider = cone.gameObject.AddComponent<BoxCollider>();
                changed = true;
            }
            coneCollider.center = new Vector3(0f, 0.62f, 0f);
            coneCollider.size = new Vector3(0.95f, 1.25f, 0.95f);
            coneCollider.isTrigger = false;
        }

        return changed;
    }

    private static bool ConfigureFixedObstacleRigidbody(GameObject obstacle)
    {
        Rigidbody body = obstacle.GetComponent<Rigidbody>();
        bool added = false;
        if (body == null)
        {
            body = obstacle.AddComponent<Rigidbody>();
            added = true;
        }

        body.isKinematic = true;
        body.useGravity = false;
        body.detectCollisions = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.constraints = RigidbodyConstraints.FreezeAll;
        body.maxDepenetrationVelocity = 10f;
        return added;
    }

    private static void CreateColoredTrafficCone(
        Vector3 localPosition,
        Material orange,
        Material white,
        Material black,
        Transform parent)
    {
        Transform cone = CreateGroup("Orange and White Traffic Cone", parent);
        cone.localPosition = localPosition;

        GameObject baseObject = CreateCube(
            "Black Cone Base",
            Vector3.zero,
            new Vector3(0.92f, 0.12f, 0.92f),
            black,
            cone,
            true,
            true);
        baseObject.transform.localPosition = new Vector3(0f, 0.06f, 0f);

        CreateConeSection(
            "Orange Lower Cone",
            new Vector3(0f, 0.34f, 0f),
            new Vector3(0.72f, 0.22f, 0.72f),
            orange,
            cone);
        CreateConeSection(
            "White Reflective Band",
            new Vector3(0f, 0.63f, 0f),
            new Vector3(0.52f, 0.09f, 0.52f),
            white,
            cone);
        CreateConeSection(
            "Orange Upper Cone",
            new Vector3(0f, 0.88f, 0f),
            new Vector3(0.34f, 0.17f, 0.34f),
            orange,
            cone);
        CreateConeSection(
            "Orange Cone Tip",
            new Vector3(0f, 1.12f, 0f),
            new Vector3(0.15f, 0.08f, 0.15f),
            orange,
            cone);
    }

    private static void CreateConeSection(
        string sectionName,
        Vector3 localPosition,
        Vector3 localScale,
        Material material,
        Transform parent)
    {
        GameObject section = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        section.name = sectionName;
        section.transform.SetParent(parent, false);
        section.transform.localPosition = localPosition;
        section.transform.localScale = localScale;
        section.GetComponent<Renderer>().sharedMaterial = material;
        RemoveCollider(section);
    }

    private static void CreateBoardBorderPiece(
        Vector3 localPosition,
        Vector3 localScale,
        Material material,
        Transform parent)
    {
        GameObject border = CreateCube(
            "White Board Border",
            Vector3.zero,
            localScale,
            material,
            parent,
            false,
            true);
        border.transform.localPosition = localPosition;
    }

    private void BuildStartAndFinish(Transform parent)
    {
        CreateCheckpoint(
            "START",
            StartPosition + Vector3.up * 0.24f,
            startGreen,
            parent);
        CreateCheckpoint(
            "FINISH",
            FinishPosition + Vector3.up * 0.24f,
            finishRed,
            parent);
    }

    private void CreateCheckpoint(string label, Vector3 position, Material material, Transform parent)
    {
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        marker.name = label + " Point";
        marker.transform.SetParent(parent, false);
        marker.transform.position = position;
        marker.transform.localScale = new Vector3(16f, 0.12f, 16f);
        marker.GetComponent<Renderer>().sharedMaterial = material;
        RemoveCollider(marker);

        CreateCube(
            label + " Road Band",
            position + Vector3.up * 0.08f,
            new Vector3(14f, 0.04f, 3f),
            material,
            parent,
            false);

        GameObject textObject = new GameObject(label + " Label");
        textObject.transform.SetParent(parent, false);
        textObject.transform.position = position + new Vector3(-8f, 0.25f, 0f);
        textObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        TextMesh text = textObject.AddComponent<TextMesh>();
        text.text = label;
        text.fontSize = 64;
        text.characterSize = 2.2f;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.color = Color.white;
    }

    private void BuildBuildings(Transform parent)
    {
        const int copiesPerDesign = 3;
        float[] heights =
        {
            22f, 34f, 48f, 72f, 110f,
            26f, 58f, 135f, 42f, 88f,
            30f, 64f, 120f, 38f, 78f,
            25f, 52f, 145f, 68f, 98f
        };

        var placedBuildings = new List<Vector3>();
        var placedBuildingRadii = new List<float>();
        int totalBuildings = heights.Length * copiesPerDesign;
        float totalRoadLength = 0f;
        for (int routeIndex = 0; routeIndex < generatedMainRoutes.Count; routeIndex++)
        {
            totalRoadLength += CalculatePathLength(generatedMainRoutes[routeIndex]);
        }

        for (int instanceIndex = 0; instanceIndex < totalBuildings; instanceIndex++)
        {
            int designIndex = instanceIndex % heights.Length;
            int copyNumber = instanceIndex / heights.Length + 1;
            float networkDistance =
                totalRoadLength * ((instanceIndex + 0.5f) / totalBuildings);
            int routeIndex;
            float progress;
            GetRoadAnchorAtNetworkDistance(
                networkDistance,
                out routeIndex,
                out progress);
            float sideSign = instanceIndex % 2 == 0 ? -1f : 1f;
            float width = 30f + (designIndex % 5) * 7f;
            float depth = 28f + ((designIndex * 3) % 5) * 6f;
            float buildingRadius =
                Mathf.Sqrt(width * width + depth * depth) * 0.5f;
            float roadSetback =
                DefaultRoadHalfWidth()
                + depth * 0.5f
                + 12f
                + (designIndex % 3) * 8f;

            Vector3 roadPoint = GetPointAtProgress(generatedMainRoutes[routeIndex], progress);
            Vector3 roadDirection = GetDirectionAtProgress(generatedMainRoutes[routeIndex], progress);
            roadPoint.y = 0f;
            roadDirection.y = 0f;
            roadDirection.Normalize();
            Vector3 roadSide = new Vector3(-roadDirection.z, 0f, roadDirection.x);
            Vector3 position = FindClearBuildingPosition(
                roadPoint,
                roadDirection,
                roadSide,
                sideSign,
                roadSetback,
                depth,
                buildingRadius,
                placedBuildings,
                placedBuildingRadii);
            placedBuildings.Add(position);
            placedBuildingRadii.Add(buildingRadius);

            // The building's front facade faces its associated road.
            Vector3 facingRoad = roadPoint - position;
            facingRoad.y = 0f;
            facingRoad.Normalize();
            Quaternion roadFacingRotation = Quaternion.LookRotation(facingRoad, Vector3.up);
            BuildBuildingDesign(
                designIndex,
                copyNumber,
                position,
                heights[designIndex],
                roadFacingRotation,
                parent);
        }
    }

    private void GetRoadAnchorAtNetworkDistance(
        float networkDistance,
        out int routeIndex,
        out float progress)
    {
        routeIndex = 0;
        progress = 0.5f;

        for (int i = 0; i < generatedMainRoutes.Count; i++)
        {
            float routeLength = CalculatePathLength(generatedMainRoutes[i]);
            if (networkDistance <= routeLength || i == generatedMainRoutes.Count - 1)
            {
                routeIndex = i;
                progress = Mathf.Clamp(
                    networkDistance / Mathf.Max(routeLength, 0.001f),
                    0.035f,
                    0.965f);
                return;
            }
            networkDistance -= routeLength;
        }
    }

    private Vector3 FindClearBuildingPosition(
        Vector3 roadPoint,
        Vector3 roadDirection,
        Vector3 roadSide,
        float preferredSide,
        float initialSetback,
        float buildingDepth,
        float buildingRadius,
        List<Vector3> placedBuildings,
        List<float> placedBuildingRadii)
    {
        Vector3 bestPosition =
            ClampBuildingToMap(roadPoint + roadSide * preferredSide * initialSetback);
        float bestClearanceScore = float.MinValue;
        float requiredRoadClearance =
            Mathf.Max(buildingDepth * 0.5f + BuildingRoadEdgeBuffer,
                buildingRadius + BuildingRoadEdgeBuffer);
        float requiredJunctionClearance =
            buildingRadius + DefaultRoadHalfWidth() + BuildingJunctionBuffer;

        for (int attempt = 0; attempt < 44; attempt++)
        {
            float side = attempt % 2 == 0 ? preferredSide : -preferredSide;
            int searchRing = attempt / 4;
            float setback = initialSetback + searchRing * 16f;
            int longitudinalStep = attempt % 4;
            float longitudinalOffset = longitudinalStep == 0
                ? 0f
                : (longitudinalStep % 2 == 0 ? -1f : 1f)
                    * (42f + searchRing * 14f);
            Vector3 candidate = ClampBuildingToMap(
                roadPoint
                + roadDirection * longitudinalOffset
                + roadSide * side * setback);

            bool overlapsBuilding = false;
            for (int i = 0; i < placedBuildings.Count; i++)
            {
                float requiredSpacing =
                    (buildingRadius + placedBuildingRadii[i]) * 0.72f + 10f;
                if (Vector3.Distance(candidate, placedBuildings[i]) < requiredSpacing)
                {
                    overlapsBuilding = true;
                    break;
                }
            }

            float roadClearance = DistanceToRoadNetwork(candidate);
            float junctionClearance = DistanceToNearestIntersection(candidate);
            if (!overlapsBuilding
                && roadClearance >= requiredRoadClearance
                && junctionClearance >= requiredJunctionClearance)
            {
                return candidate;
            }

            float clearanceScore =
                Mathf.Min(
                    roadClearance - requiredRoadClearance,
                    junctionClearance - requiredJunctionClearance)
                - (overlapsBuilding ? 1000f : 0f);
            if (clearanceScore > bestClearanceScore)
            {
                bestClearanceScore = clearanceScore;
                bestPosition = candidate;
            }
        }

        return bestPosition;
    }

    private float DistanceToRoadNetwork(Vector3 position)
    {
        float nearestDistance = float.MaxValue;
        if (generatedRoadClearanceRoutes.Count > 0)
        {
            for (int routeIndex = 0;
                 routeIndex < generatedRoadClearanceRoutes.Count;
                 routeIndex++)
            {
                RoadClearanceRoute route =
                    generatedRoadClearanceRoutes[routeIndex];
                for (int i = 0; i < route.Points.Length - 1; i++)
                {
                    float edgeDistance =
                        DistancePointToSegmentXZ(
                            position,
                            route.Points[i],
                            route.Points[i + 1])
                        - route.HalfWidth;
                    nearestDistance = Mathf.Min(nearestDistance, edgeDistance);
                }
            }

            return nearestDistance;
        }

        foreach (Vector3[] route in generatedMainRoutes)
        {
            for (int i = 0; i < route.Length - 1; i++)
            {
                float edgeDistance =
                    DistancePointToSegmentXZ(position, route[i], route[i + 1])
                    - DefaultRoadHalfWidth();
                nearestDistance = Mathf.Min(nearestDistance, edgeDistance);
            }
        }
        return nearestDistance;
    }

    private float DistanceToNearestIntersection(Vector3 position)
    {
        float nearestDistance = float.MaxValue;
        for (int i = 0; i < generatedIntersectionPoints.Count; i++)
        {
            Vector2 buildingPoint = new Vector2(position.x, position.z);
            Vector2 intersectionPoint = new Vector2(
                generatedIntersectionPoints[i].x,
                generatedIntersectionPoints[i].z);
            nearestDistance = Mathf.Min(
                nearestDistance,
                Vector2.Distance(buildingPoint, intersectionPoint));
        }
        return nearestDistance;
    }

    private static Vector3 ClosestPointOnSegment(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector3 segment = end - start;
        float lengthSquared = segment.sqrMagnitude;
        if (lengthSquared < 0.001f)
        {
            return start;
        }

        float progress = Mathf.Clamp01(Vector3.Dot(point - start, segment) / lengthSquared);
        return start + segment * progress;
    }

    private static Vector3 GetDirectionAtProgress(Vector3[] path, float progress)
    {
        float pathLength = CalculatePathLength(path);
        float targetDistance = Mathf.Clamp01(progress) * pathLength;
        float travelled = 0f;

        for (int i = 0; i < path.Length - 1; i++)
        {
            float segmentLength = Vector3.Distance(path[i], path[i + 1]);
            if (travelled + segmentLength >= targetDistance)
            {
                return (path[i + 1] - path[i]).normalized;
            }
            travelled += segmentLength;
        }

        return (path[path.Length - 1] - path[path.Length - 2]).normalized;
    }

    private static Vector3 ClampBuildingToMap(Vector3 position)
    {
        return new Vector3(
            Mathf.Clamp(position.x, -890f, 890f),
            0f,
            Mathf.Clamp(position.z, -2300f, 2300f));
    }

    private void BuildBuildingDesign(
        int designIndex,
        int copyNumber,
        Vector3 position,
        float height,
        Quaternion rotation,
        Transform parent)
    {
        Transform building = CreateGroup(
            "Building Design " + (designIndex + 1).ToString("00")
            + " - Copy " + copyNumber,
            parent);
        building.position = position;
        building.rotation = rotation;

        float width = 30f + (designIndex % 5) * 7f;
        float depth = 28f + ((designIndex * 3) % 5) * 6f;
        Color bodyColour = Color.HSVToRGB((0.055f + designIndex * 0.073f) % 1f, 0.22f, 0.62f);
        Material bodyMaterial = CreateMaterial(
            "Building " + (designIndex + 1) + " Material",
            bodyColour,
            0.15f + (designIndex % 3) * 0.2f);

        CreateCube(
            "Building Body",
            building.position + Vector3.up * (height * 0.5f),
            new Vector3(width, height, depth),
            bodyMaterial,
            building,
            true,
            true).transform.localPosition = new Vector3(0f, height * 0.5f, 0f);

        float glassHeight = Mathf.Max(8f, height * 0.72f);
        float glassY = height * 0.48f;
        CreateFacadePanel(new Vector3(0f, glassY, depth * 0.501f), new Vector3(width * 0.62f, glassHeight, 0.35f), building);
        CreateFacadePanel(new Vector3(0f, glassY, -depth * 0.501f), new Vector3(width * 0.62f, glassHeight, 0.35f), building);
        CreateFacadePanel(new Vector3(width * 0.501f, glassY, 0f), new Vector3(0.35f, glassHeight, depth * 0.55f), building);
        CreateFacadePanel(new Vector3(-width * 0.501f, glassY, 0f), new Vector3(0.35f, glassHeight, depth * 0.55f), building);

        int roofStyle = designIndex % 4;
        if (roofStyle == 0)
        {
            CreateCube(
                "Roof Crown",
                building.position,
                new Vector3(width * 0.7f, 7f, depth * 0.7f),
                concrete,
                building,
                true,
                true).transform.localPosition = new Vector3(0f, height + 3.5f, 0f);
        }
        else if (roofStyle == 1)
        {
            GameObject roof = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            roof.name = "Round Roof";
            roof.transform.SetParent(building, false);
            roof.transform.localPosition = new Vector3(0f, height + 3f, 0f);
            roof.transform.localScale = new Vector3(width * 0.32f, 3f, width * 0.32f);
            roof.GetComponent<Renderer>().sharedMaterial = concrete;
        }
        else if (roofStyle == 2)
        {
            CreateCube(
                "Stepped Upper Floor",
                building.position,
                new Vector3(width * 0.72f, height * 0.18f, depth * 0.72f),
                bodyMaterial,
                building,
                true,
                true).transform.localPosition = new Vector3(0f, height + height * 0.09f, 0f);
        }
        else
        {
            CreateCube(
                "Offset Roof",
                building.position,
                new Vector3(width * 0.72f, 5f, depth * 0.5f),
                concrete,
                building,
                true,
                true).transform.localPosition = new Vector3(width * 0.12f, height + 2.5f, 0f);
        }

        // A unique accent block changes the silhouette of every design.
        Material accent = CreateMaterial(
            "Building " + (designIndex + 1) + " Accent",
            Color.Lerp(bodyColour, Color.white, 0.38f),
            0.35f);
        CreateCube(
            "Design Accent",
            building.position,
            new Vector3(3f + designIndex % 4, height * (0.35f + (designIndex % 3) * 0.1f), depth + 1f),
            accent,
            building,
            false,
            true).transform.localPosition = new Vector3(
                -width * 0.28f + (designIndex % 3) * width * 0.28f,
                height * 0.45f,
                0f);
    }

    private void CreateFacadePanel(Vector3 localPosition, Vector3 localScale, Transform parent)
    {
        GameObject panel = CreateCube(
            "Window Panel",
            parent.position,
            localScale,
            darkGlass,
            parent,
            false,
            true);
        panel.transform.localPosition = localPosition;
    }

    private Transform CreateGroup(string groupName)
    {
        return CreateGroup(groupName, generatedRoot);
    }

    private static Transform CreateGroup(string groupName, Transform parent)
    {
        var group = new GameObject(groupName);
        group.transform.SetParent(parent, false);
        return group.transform;
    }

    private static GameObject CreateCube(
        string objectName,
        Vector3 worldPosition,
        Vector3 scale,
        Material material,
        Transform parent,
        bool keepCollider,
        bool useLocalTransform = false)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = objectName;
        cube.transform.SetParent(parent, false);
        if (useLocalTransform)
        {
            cube.transform.localPosition = worldPosition;
        }
        else
        {
            cube.transform.position = worldPosition;
        }
        cube.transform.localScale = scale;
        cube.GetComponent<Renderer>().sharedMaterial = material;

        if (!keepCollider)
        {
            RemoveCollider(cube);
        }

        return cube;
    }

    private static void RemoveCollider(GameObject gameObject)
    {
        Collider collider = gameObject.GetComponent<Collider>();
        if (collider == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Destroy(collider);
        }
        else
        {
            DestroyImmediate(collider);
        }
    }

    private void CreateMaterials()
    {
        Texture2D asphaltTexture = CreateAsphaltAlbedoTexture(
            "2K Procedural Road Asphalt",
            new Color32(24, 25, 25, 255),
            new Color32(58, 59, 57, 255),
            0.09f);
        Texture2D asphaltNormal = CreateAsphaltNormalTexture(
            "2K Procedural Road Asphalt Normal",
            asphaltTexture,
            3.8f);

        Texture2D fadedTexture = CreateAsphaltAlbedoTexture(
            "2K Weathered Shortcut Asphalt",
            new Color32(42, 39, 35, 255),
            new Color32(83, 79, 69, 255),
            0.18f);
        Texture2D fadedNormal = CreateAsphaltNormalTexture(
            "2K Weathered Shortcut Asphalt Normal",
            fadedTexture,
            3.1f);

        asphalt = CreateMaterial("Road Asphalt 2K", new Color(0.78f, 0.79f, 0.76f), 0.18f);
        ApplyRoadPbrTextures(asphalt, asphaltTexture, asphaltNormal, 0.42f);
        fadedAsphalt = CreateMaterial("Faded Shortcut Asphalt 2K", new Color(0.82f, 0.78f, 0.68f), 0.08f);
        ApplyRoadPbrTextures(fadedAsphalt, fadedTexture, fadedNormal, 0.32f);
        asphaltPatch = CreateMaterial("Dark Asphalt Repair Patches", new Color(0.032f, 0.034f, 0.034f), 0.06f);
        roadCrack = CreateMaterial("Fine Black Road Cracks", new Color(0.012f, 0.011f, 0.01f), 0.01f);
        shoulderDust = CreateMaterial("Dusty Road Shoulder", new Color(0.24f, 0.225f, 0.19f), 0.02f);
        roadWhite = CreateMaterial("Road White", new Color(0.92f, 0.92f, 0.86f), 0.2f);
        roadYellow = CreateMaterial("Road Centre Yellow", new Color(0.95f, 0.68f, 0.08f), 0.2f);
        concrete = CreateMaterial("Median Concrete", new Color(0.34f, 0.35f, 0.34f), 0.05f);
        roadBoundary = CreateMaterial("Road Safety Boundary", new Color(0.66f, 0.67f, 0.64f), 0.18f);
        startGreen = CreateMaterial("Start Green", new Color(0.05f, 0.72f, 0.18f), 0.15f);
        finishRed = CreateMaterial("Finish Red", new Color(0.85f, 0.06f, 0.04f), 0.15f);
        darkGlass = CreateMaterial("Dark Building Glass", new Color(0.035f, 0.13f, 0.19f), 0.82f);
    }

    private Texture2D CreateAsphaltAlbedoTexture(
        string textureName,
        Color32 lowColour,
        Color32 highColour,
        float warmDust)
    {
        var texture = new Texture2D(
            RoadTextureSize,
            RoadTextureSize,
            TextureFormat.RGBA32,
            true)
        {
            name = textureName,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8
        };
        var pixels = new Color32[RoadTextureSize * RoadTextureSize];
        int seed = mapSeed + textureName.GetHashCode();

        for (int y = 0; y < RoadTextureSize; y++)
        {
            for (int x = 0; x < RoadTextureSize; x++)
            {
                float fineNoise =
                    Mathf.PerlinNoise((x + seed) * 0.078f, (y - seed) * 0.078f);
                float stoneNoise =
                    Mathf.PerlinNoise((x - seed) * 0.021f, (y + seed) * 0.021f);
                float longStreaks =
                    Mathf.PerlinNoise((x + seed) * 0.006f, (y - seed) * 0.0018f);
                float speckles = Hash01(x, y, seed);
                float crackMask =
                    Mathf.PerlinNoise((x + seed) * 0.034f, (y + seed) * 0.012f);

                float blend =
                    Mathf.Clamp01(
                        fineNoise * 0.42f
                        + stoneNoise * 0.34f
                        + longStreaks * 0.18f
                        + speckles * 0.06f);
                Color colour = Color.Lerp((Color)lowColour, (Color)highColour, blend);

                if (speckles > 0.965f)
                {
                    colour = Color.Lerp(colour, Color.white, 0.20f);
                }
                else if (speckles < 0.035f)
                {
                    colour = Color.Lerp(colour, Color.black, 0.25f);
                }

                if (crackMask > 0.69f && fineNoise < 0.38f)
                {
                    colour = Color.Lerp(colour, Color.black, 0.28f);
                }

                float dustBand =
                    Mathf.Pow(Mathf.Abs((x / (float)RoadTextureSize) - 0.5f) * 2f, 3f);
                colour = Color.Lerp(
                    colour,
                    new Color(0.38f, 0.34f, 0.27f),
                    dustBand * warmDust);
                pixels[y * RoadTextureSize + x] = colour;
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(true, false);
        generatedTextures.Add(texture);
        return texture;
    }

    private Texture2D CreateAsphaltNormalTexture(
        string textureName,
        Texture2D albedo,
        float strength)
    {
        Color32[] source = albedo.GetPixels32();
        var texture = new Texture2D(
            RoadTextureSize,
            RoadTextureSize,
            TextureFormat.RGBA32,
            true)
        {
            name = textureName,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8
        };
        var normalPixels = new Color32[source.Length];

        for (int y = 0; y < RoadTextureSize; y++)
        {
            int yUp = (y + 1) % RoadTextureSize;
            int yDown = (y + RoadTextureSize - 1) % RoadTextureSize;
            for (int x = 0; x < RoadTextureSize; x++)
            {
                int xRight = (x + 1) % RoadTextureSize;
                int xLeft = (x + RoadTextureSize - 1) % RoadTextureSize;
                float left = PixelIntensity(source[y * RoadTextureSize + xLeft]);
                float right = PixelIntensity(source[y * RoadTextureSize + xRight]);
                float down = PixelIntensity(source[yDown * RoadTextureSize + x]);
                float up = PixelIntensity(source[yUp * RoadTextureSize + x]);

                Vector3 normal = new Vector3(
                    (left - right) * strength,
                    (down - up) * strength,
                    1f).normalized;
                normalPixels[y * RoadTextureSize + x] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt((normal.x * 0.5f + 0.5f) * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt((normal.y * 0.5f + 0.5f) * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt((normal.z * 0.5f + 0.5f) * 255f), 0, 255),
                    255);
            }
        }

        texture.SetPixels32(normalPixels);
        texture.Apply(true, false);
        generatedTextures.Add(texture);
        return texture;
    }

    private static float PixelIntensity(Color32 pixel)
    {
        return (pixel.r + pixel.g + pixel.b) / 765f;
    }

    private static float Hash01(int x, int y, int seed)
    {
        unchecked
        {
            uint value =
                (uint)x * 374761393u
                + (uint)y * 668265263u
                + (uint)seed * 2246822519u;
            value = (value ^ (value >> 13)) * 1274126177u;
            value ^= value >> 16;
            return (value & 0x00FFFFFF) / 16777215f;
        }
    }

    private static void ApplyRoadPbrTextures(
        Material material,
        Texture2D albedo,
        Texture2D normal,
        float normalScale)
    {
        if (material == null)
        {
            return;
        }

        if (material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", albedo);
        }
        if (material.HasProperty("_MainTex"))
        {
            material.SetTexture("_MainTex", albedo);
        }
        if (material.HasProperty("_BumpMap"))
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        if (material.HasProperty("_BumpScale"))
        {
            material.SetFloat("_BumpScale", normalScale);
        }
        if (material.HasProperty("_Metallic"))
        {
            material.SetFloat("_Metallic", 0f);
        }
    }

    private Material CreateMaterial(string materialName, Color colour, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        if (shader == null)
        {
            return null;
        }

        var material = new Material(shader)
        {
            name = materialName,
            color = colour
        };
        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", colour);
        }
        if (material.HasProperty("_Smoothness"))
        {
            material.SetFloat("_Smoothness", smoothness);
        }

        generatedMaterials.Add(material);
        return material;
    }

    private void DestroyGeneratedCity()
    {
        PreserveExistingRoadSafetyBoundaries();
        Transform existing = transform.Find(GeneratedRootName);
        if (existing != null)
        {
            DestroyGeneratedObject(existing.gameObject);
        }
        generatedRoot = null;
    }

    private void DestroyManualRoadSafetyBoundaries()
    {
        Transform manualRoot = transform.Find(ManualBoundaryRootName);
        if (manualRoot != null)
        {
            DestroyGeneratedObject(manualRoot.gameObject);
        }
        keepExistingManualBoundaryLayout = false;
        manualBoundarySequence = 0;
    }

    private void ApplyPermanentBoundaryOverrides()
    {
        Transform manualRoot = transform.Find(ManualBoundaryRootName);
        if (manualRoot == null)
        {
            return;
        }

        bool changed = false;
        changed |= EnsureBoundary005Split(manualRoot);

        Transform boundary006 = manualRoot.Find("Road Safety Boundary 006");
        if (boundary006 != null
            && !Mathf.Approximately(boundary006.localScale.z, 700.8f))
        {
            Vector3 scale = boundary006.localScale;
            scale.z = 700.8f;
            boundary006.localScale = scale;
            changed = true;
        }

        Transform boundary003 = manualRoot.Find("Road Safety Boundary 003");
        if (boundary003 != null
            && !Mathf.Approximately(boundary003.localScale.z, 366.7999f))
        {
            Vector3 scale = boundary003.localScale;
            scale.z = 366.7999f;
            boundary003.localScale = scale;
            changed = true;
        }

        Transform boundary088 = manualRoot.Find("Road Safety Boundary 088");
        if (boundary088 != null
            && !Mathf.Approximately(boundary088.localScale.z, 300.8f))
        {
            Vector3 scale = boundary088.localScale;
            scale.z = 300.8f;
            boundary088.localScale = scale;
            changed = true;
        }

        Transform boundary128 = manualRoot.Find("Road Safety Boundary 128");
        if (boundary128 != null
            && !Mathf.Approximately(boundary128.localScale.z, 304.8f))
        {
            Vector3 scale = boundary128.localScale;
            scale.z = 304.8f;
            boundary128.localScale = scale;
            changed = true;
        }

        string[] deletedBoundaryNames =
        {
            "Road Safety Boundary 010",
            "Road Safety Boundary 035",
            "Road Safety Boundary 033",
            "Road Safety Boundary 042",
            "Road Safety Boundary 043",
            "Road Safety Boundary 045",
            "Road Safety Boundary 047",
            "Road Safety Boundary 049",
            "Road Safety Boundary 059",
            "Road Safety Boundary 061",
            "Road Safety Boundary 005 Part 2"

        };
        for (int i = 0; i < deletedBoundaryNames.Length; i++)
        {
            Transform deletedBoundary = manualRoot.Find(deletedBoundaryNames[i]);
            if (deletedBoundary != null)
            {
                DestroyGeneratedObject(deletedBoundary.gameObject);
                changed = true;
            }
        }

#if UNITY_EDITOR
        if (changed && gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    private bool EnsureBoundary005Split(Transform manualRoot)
    {
        Transform source = manualRoot.Find("Road Safety Boundary 005");
        if (source == null)
        {
            return false;
        }

        bool changed = false;
        Vector3 sourceScale = source.localScale;
        if (!Mathf.Approximately(sourceScale.z, Boundary005PartLength))
        {
            sourceScale.z = Boundary005PartLength;
            source.localScale = sourceScale;
            changed = true;
        }

        Renderer sourceRenderer = source.GetComponent<Renderer>();
        Material[] sourceMaterials = sourceRenderer != null
            ? sourceRenderer.sharedMaterials
            : null;
        Vector3 centre = source.localPosition;
        Quaternion rotation = source.localRotation;
        Vector3 localForward = rotation * Vector3.forward;

        for (int partIndex = 0; partIndex < Boundary005PartCount; partIndex++)
        {
            string partName = GetBoundary005PartName(partIndex);
            Transform part = partIndex == 2
                ? source
                : manualRoot.Find(partName);
            if (part == null)
            {
                GameObject partObject =
                    GameObject.CreatePrimitive(PrimitiveType.Cube);
                partObject.name = partName;
                part = partObject.transform;
                part.SetParent(manualRoot, false);
                changed = true;
            }

            Vector3 expectedPosition =
                centre
                + localForward
                * ((partIndex - 2) * Boundary005PartLength);
            Vector3 expectedScale = sourceScale;
            expectedScale.z = Boundary005PartLength;

            if (part.localPosition != expectedPosition)
            {
                part.localPosition = expectedPosition;
                changed = true;
            }
            if (part.localRotation != rotation)
            {
                part.localRotation = rotation;
                changed = true;
            }
            if (part.localScale != expectedScale)
            {
                part.localScale = expectedScale;
                changed = true;
            }

            Renderer partRenderer = part.GetComponent<Renderer>();
            if (partRenderer != null
                && sourceMaterials != null
                && !MaterialsMatch(partRenderer.sharedMaterials, sourceMaterials))
            {
                partRenderer.sharedMaterials = sourceMaterials;
                changed = true;
            }

            BoxCollider collider = part.GetComponent<BoxCollider>();
            if (collider == null)
            {
                collider = part.gameObject.AddComponent<BoxCollider>();
                changed = true;
            }
            if (collider.size != Vector3.one)
            {
                collider.size = Vector3.one;
                changed = true;
            }
            if (collider.center != Vector3.zero)
            {
                collider.center = Vector3.zero;
                changed = true;
            }
        }

        return changed;
    }

    private static string GetBoundary005PartName(int partIndex)
    {
        return partIndex == 2
            ? "Road Safety Boundary 005"
            : "Road Safety Boundary 005 Part " + (partIndex + 1);
    }

    private static bool MaterialsMatch(Material[] first, Material[] second)
    {
        if (first == null || second == null || first.Length != second.Length)
        {
            return false;
        }

        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i])
            {
                return false;
            }
        }

        return true;
    }

    private void DestroyMaterials()
    {
        var preservedMaterials = new HashSet<Material>();
        Transform manualBoundaries = transform.Find(ManualBoundaryRootName);
        if (manualBoundaries != null)
        {
            foreach (Renderer boundaryRenderer
                     in manualBoundaries.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material material in boundaryRenderer.sharedMaterials)
                {
                    if (material != null)
                    {
                        preservedMaterials.Add(material);
                    }
                }
            }
        }

        foreach (Material material in generatedMaterials)
        {
            if (!preservedMaterials.Contains(material))
            {
                DestroyGeneratedObject(material);
            }
        }
        generatedMaterials.Clear();

        foreach (Texture2D texture in generatedTextures)
        {
            DestroyGeneratedObject(texture);
        }
        generatedTextures.Clear();
    }

    private void PreserveExistingRoadSafetyBoundaries()
    {
        if (Application.isPlaying)
        {
            return;
        }

        Transform cityRoot = transform.Find(GeneratedRootName);
        if (cityRoot == null)
        {
            return;
        }

        var boundaries = new List<Transform>();
        foreach (Transform child in cityRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.StartsWith("Road Safety Boundary"))
            {
                boundaries.Add(child);
            }
        }
        if (boundaries.Count == 0)
        {
            return;
        }

        Transform manualRoot = transform.Find(ManualBoundaryRootName);
        if (manualRoot == null)
        {
            manualRoot = new GameObject(ManualBoundaryRootName).transform;
            manualRoot.SetParent(transform, false);
        }

        foreach (Transform boundary in boundaries)
        {
            // worldPositionStays keeps every manual position, rotation and
            // scale exactly as it was before leaving the generated hierarchy.
            boundary.SetParent(manualRoot, true);
        }

#if UNITY_EDITOR
        if (gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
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

    private void EnsureManualRoadSafetyBoundaries()
    {
        if (HasManualRoadSafetyBoundaries())
        {
            return;
        }

        if (roadBoundary == null)
        {
            roadBoundary = CreateMaterial(
                "Road Safety Boundary",
                new Color(0.66f, 0.67f, 0.64f),
                0.18f);
        }

        PrepareManualBoundaryGeneration();
        Vector3 forward = GetRaceDirection();
        Vector3 left = new Vector3(-forward.z, 0f, forward.x);
        Vector3 right = -left;
        Vector3 curvedRoadEntry =
            StartPosition + forward * curvedRoadEntryDistance;
        Vector3 curvedRoadExit =
            curvedRoadEntry + forward * curvedRoadLengthAlongMain;
        float rightSideSpacing =
            Mathf.Max(210f, Mathf.Abs(curvedRoadSideOffset) + 70f);
        Vector3 rightSideStraightStart =
            curvedRoadExit + forward * 210f + right * rightSideSpacing;
        Vector3 flyoverRoadAnchor =
            rightSideStraightStart
            + forward * (OppositeCurveStraightLength * FlyoverConnectionProgress);
        Vector3 rightSideStraightEnd =
            rightSideStraightStart + forward * OppositeCurveStraightLength;
        Vector3 oppositeCurveRejoin =
            curvedRoadExit
            + forward * (230f + OppositeCurveStraightLength + 360f);
        Vector3[] mainRoad =
        {
            StartPosition,
            curvedRoadEntry,
            curvedRoadExit,
            oppositeCurveRejoin,
            FinishPosition
        };
        Vector3[] originalCurvedRoad = BuildShallowCurvedConnector(
            curvedRoadEntry,
            curvedRoadExit,
            forward,
            left);
        int branchJunctionIndex;
        Vector3[] curvedRoad = InsertPointAtProgress(
            originalCurvedRoad,
            ExistingCurveBranchProgress,
            out branchJunctionIndex);
        Vector3 branchJunction = curvedRoad[branchJunctionIndex];
        Vector3 branchDirection =
            GetDirectionAtProgress(curvedRoad, ExistingCurveBranchProgress);
        Vector3[] branchStraight =
        {
            branchJunction,
            branchJunction + branchDirection * NewBranchStraightLength
        };
        Vector3[] rightSideExtension = CombinePaths(
            SampleCubicBezier(
                curvedRoadExit,
                curvedRoadExit + forward * 125f + right * 22f,
                rightSideStraightStart - forward * 125f - right * 16f,
                rightSideStraightStart,
                14),
            new[]
            {
                rightSideStraightStart,
                flyoverRoadAnchor,
                rightSideStraightEnd
            },
            SampleCubicBezier(
                rightSideStraightEnd,
                rightSideStraightEnd + forward * 140f + right * 26f,
                oppositeCurveRejoin - forward * 175f + right * 72f,
                oppositeCurveRejoin,
                18));
        int flyoverConnectionIndex = FindClosestPointIndex(
            rightSideExtension,
            flyoverRoadAnchor);

        CreateManualBoundariesAlongPath(
            mainRoad,
            mainRoadWidth * roadWidthMultiplier,
            new HashSet<int> { 1, 2, 3 });
        CreateManualBoundariesAlongPath(
            curvedRoad,
            mainRoadWidth * roadWidthMultiplier,
            new HashSet<int> { branchJunctionIndex });
        CreateManualBoundariesAlongPath(
            rightSideExtension,
            mainRoadWidth * roadWidthMultiplier,
            new HashSet<int> { flyoverConnectionIndex });
        CreateManualBoundariesAlongPath(
            branchStraight,
            mainRoadWidth * roadWidthMultiplier);

#if UNITY_EDITOR
        if (gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    private void CreateManualBoundariesAlongPath(
        Vector3[] points,
        float width,
        HashSet<int> openBoundaryAtPointIndices = null)
    {
        for (int i = 0; i < points.Length - 1; i++)
        {
            CreateRoadBoundaries(
                points[i],
                points[i + 1],
                width,
                GetOrCreateManualBoundaryRoot(),
                i == 0
                    || (openBoundaryAtPointIndices != null
                        && openBoundaryAtPointIndices.Contains(i))
                    ? GetBoundaryOpening(i == 0)
                    : 0f,
                i == points.Length - 2
                    || (openBoundaryAtPointIndices != null
                        && openBoundaryAtPointIndices.Contains(i + 1))
                    ? GetBoundaryOpening(i == points.Length - 2)
                    : 0f);
        }
    }

    private void PrepareManualBoundaryGeneration()
    {
        manualBoundarySequence = 0;
        keepExistingManualBoundaryLayout = HasManualRoadSafetyBoundaries();
    }

    private bool HasManualRoadSafetyBoundaries()
    {
        Transform manualRoot = transform.Find(ManualBoundaryRootName);
        if (manualRoot == null)
        {
            return false;
        }

        foreach (Transform child
                 in manualRoot.GetComponentsInChildren<Transform>(true))
        {
            if (child != manualRoot
                && child.name.StartsWith("Road Safety Boundary"))
            {
                return true;
            }
        }
        return false;
    }

    private Transform GetOrCreateManualBoundaryRoot()
    {
        Transform manualRoot = transform.Find(ManualBoundaryRootName);
        if (manualRoot == null)
        {
            manualRoot = new GameObject(ManualBoundaryRootName).transform;
            manualRoot.SetParent(transform, false);
        }
        return manualRoot;
    }
}
