using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class ProceduralDrivingCity : MonoBehaviour
{
    public static readonly Vector3 StartPosition = new Vector3(-700f, 0f, -900f);
    public static Vector3 FinishPosition { get; private set; } = new Vector3(420f, 0f, 1480f);
    public static float FinishDisplacementMetres { get; private set; } = 2630f;

    private const string GeneratedRootName = "Generated Driving City";
    private const float RoadY = 0.08f;
    private const float RoadThickness = 0.12f;
    private const float EndpointApproachLength = 100f;
    private const float EndpointBranchLength = 100f;

    [SerializeField] private int mapSeed = 74026;

    private readonly List<Material> generatedMaterials = new List<Material>();
    private readonly List<Vector3[]> generatedMainRoutes = new List<Vector3[]>();
    private readonly List<Vector3> generatedIntersectionPoints = new List<Vector3>();
    private Transform generatedRoot;

    private Material asphalt;
    private Material fadedAsphalt;
    private Material roadWhite;
    private Material roadYellow;
    private Material concrete;
    private Material startGreen;
    private Material finishRed;
    private Material darkGlass;

    private void OnEnable()
    {
        RebuildCity();
    }

    private void OnDestroy()
    {
        DestroyGeneratedCity();
        DestroyMaterials();
    }

    [ContextMenu("Rebuild Driving City")]
    public void RebuildCity()
    {
        DestroyGeneratedCity();
        DestroyMaterials();
        generatedMainRoutes.Clear();
        generatedIntersectionPoints.Clear();
        ChooseRandomFinish();
        CreateMaterials();

        var rootObject = new GameObject(GeneratedRootName);
        rootObject.hideFlags = HideFlags.DontSaveInEditor;
        generatedRoot = rootObject.transform;
        generatedRoot.SetParent(transform, false);

        Transform roads = CreateGroup("Road Network");
        BuildRoadNetwork(roads);

        Transform intersections = CreateGroup("Intersections");
        BuildIntersections(intersections);

        Transform checkpoints = CreateGroup("Start and Finish");
        BuildStartAndFinish(checkpoints);

        Transform buildings = CreateGroup("20 Building Designs");
        BuildBuildings(buildings);
    }

    private void BuildRoadNetwork(Transform parent)
    {
        BuildEndpointRoads(parent);

        float[][] routeOffsets =
        {
            new[] { -60f, 90f, -110f, 80f, -40f },
            new[] { -180f, -300f, -240f, -120f, -60f },
            new[] { 160f, 320f, 260f, 140f, 80f },
            new[] { -350f, -520f, -400f, -260f, -100f },
            new[] { 330f, 540f, 440f, 250f, 120f },
            new[] { -120f, 260f, -350f, 300f, -180f },
            new[] { 220f, -240f, 360f, -280f, 160f },
            new[] { -520f, -340f, 80f, 420f, 220f },
            new[] { 520f, 360f, -100f, -430f, -220f },
            new[] { -420f, 180f, 480f, -180f, 300f }
        };

        string[] routeNames =
        {
            "Main Road 01 - S Bend",
            "Main Road 02 - West Arc",
            "Main Road 03 - East Boulevard",
            "Main Road 04 - Outer West",
            "Main Road 05 - Outer East",
            "Main Road 06 - Winding Market Road",
            "Main Road 07 - Switchback Avenue",
            "Main Road 08 - North West Loop",
            "Main Road 09 - Cross City Curve",
            "Main Road 10 - Final Boulevard"
        };

        for (int routeIndex = 0; routeIndex < routeOffsets.Length; routeIndex++)
        {
            Vector3[] controls = BuildCurvedRouteControls(routeIndex, routeOffsets[routeIndex]);
            Vector3[] curvedRoute = SampleCatmullRomPath(controls, 6);
            generatedMainRoutes.Add(curvedRoute);

            if (routeIndex == 2 || routeIndex == 6 || routeIndex == 9)
            {
                CreateDividedRoad(routeNames[routeIndex], curvedRoute, parent);
            }
            else
            {
                CreateUndividedRoad(
                    routeNames[routeIndex],
                    curvedRoute,
                    13f + routeIndex % 3,
                    parent);
            }
        }

        BuildMeasuredConnectorStreets(parent);
        BuildBlockedRoadDetours(parent);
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

    private void CreateUndividedRoad(string roadName, Vector3[] points, float width, Transform parent)
    {
        Transform road = CreateGroup(roadName, parent);

        for (int i = 0; i < points.Length - 1; i++)
        {
            Vector3 start = points[i];
            Vector3 end = points[i + 1];
            CreateRoadSegment(start, end, width, asphalt, road);
            CreateEdgeLines(start, end, width, road);
            CreateDashedLine(start, end, 0f, roadYellow, road, 8f, 18f);
            if (i % 8 == 4)
            {
                CreateTrafficArrows(start, end, width * 0.25f, road);
            }
        }
    }

    private void CreateDividedRoad(string roadName, Vector3[] points, Transform parent)
    {
        const float carriagewayWidth = 11f;
        const float medianWidth = 4f;
        const float carriagewayOffset = 7.5f;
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

            CreateSolidLine(start + left * 12.4f, end + left * 12.4f, roadWhite, road);
            CreateSolidLine(start - left * 12.4f, end - left * 12.4f, roadWhite, road);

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
        Transform road = CreateGroup(roadName, parent);
        for (int i = 0; i < points.Length - 1; i++)
        {
            CreateRoadSegment(points[i], points[i + 1], 8f, fadedAsphalt, road);
            CreateEdgeLines(points[i], points[i + 1], 8f, roadWhite, road, 0.15f);
        }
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
            CreateCube(
                "Intersection " + (i + 1),
                position,
                new Vector3(24f, 0.10f, 24f),
                asphalt,
                parent,
                true);

            for (int stripe = -2; stripe <= 2; stripe++)
            {
                CreateCube(
                    "Crosswalk Stripe",
                    position + new Vector3(stripe * 2.4f, 0.07f, 8f),
                    new Vector3(1.1f, 0.025f, 4f),
                    roadWhite,
                    parent,
                    false);
            }
        }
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
        int totalBuildings = heights.Length * copiesPerDesign;
        for (int instanceIndex = 0; instanceIndex < totalBuildings; instanceIndex++)
        {
            int designIndex = instanceIndex % heights.Length;
            int copyNumber = instanceIndex / heights.Length + 1;
            int routeIndex = instanceIndex % generatedMainRoutes.Count;
            int slotAlongRoute = instanceIndex / generatedMainRoutes.Count;
            float progress = 0.14f + slotAlongRoute * 0.145f
                             + (routeIndex % 3) * 0.012f;
            float sideSign = slotAlongRoute % 2 == 0 ? -1f : 1f;
            float roadSetback = 58f + (designIndex % 5) * 9f;

            Vector3 roadPoint = GetPointAtProgress(generatedMainRoutes[routeIndex], progress);
            Vector3 roadDirection = GetDirectionAtProgress(generatedMainRoutes[routeIndex], progress);
            Vector3 roadSide = new Vector3(-roadDirection.z, 0f, roadDirection.x);
            Vector3 position = FindClearBuildingPosition(
                roadPoint,
                roadSide,
                sideSign,
                roadSetback,
                placedBuildings);
            placedBuildings.Add(position);

            // The building's front facade faces its associated road.
            Vector3 facingRoad = (roadPoint - position).normalized;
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

    private Vector3 FindClearBuildingPosition(
        Vector3 roadPoint,
        Vector3 roadSide,
        float preferredSide,
        float initialSetback,
        List<Vector3> placedBuildings)
    {
        Vector3 bestPosition = ClampBuildingToMap(roadPoint + roadSide * preferredSide * initialSetback);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            float side = attempt % 2 == 0 ? preferredSide : -preferredSide;
            float setback = initialSetback + (attempt / 2) * 18f;
            Vector3 candidate = ClampBuildingToMap(roadPoint + roadSide * side * setback);

            bool overlapsBuilding = false;
            foreach (Vector3 existing in placedBuildings)
            {
                if (Vector3.Distance(candidate, existing) < 72f)
                {
                    overlapsBuilding = true;
                    break;
                }
            }

            if (!overlapsBuilding && DistanceToRoadNetwork(candidate) >= 34f)
            {
                return candidate;
            }

            bestPosition = candidate;
        }

        return bestPosition;
    }

    private float DistanceToRoadNetwork(Vector3 position)
    {
        float nearestDistance = float.MaxValue;
        foreach (Vector3[] route in generatedMainRoutes)
        {
            for (int i = 0; i < route.Length - 1; i++)
            {
                Vector3 closest = ClosestPointOnSegment(position, route[i], route[i + 1]);
                nearestDistance = Mathf.Min(nearestDistance, Vector3.Distance(position, closest));
            }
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
        asphalt = CreateMaterial("Road Asphalt", new Color(0.075f, 0.08f, 0.085f), 0.08f);
        fadedAsphalt = CreateMaterial("Faded Shortcut Asphalt", new Color(0.15f, 0.14f, 0.12f), 0.02f);
        roadWhite = CreateMaterial("Road White", new Color(0.92f, 0.92f, 0.86f), 0.2f);
        roadYellow = CreateMaterial("Road Centre Yellow", new Color(0.95f, 0.68f, 0.08f), 0.2f);
        concrete = CreateMaterial("Median Concrete", new Color(0.34f, 0.35f, 0.34f), 0.05f);
        startGreen = CreateMaterial("Start Green", new Color(0.05f, 0.72f, 0.18f), 0.15f);
        finishRed = CreateMaterial("Finish Red", new Color(0.85f, 0.06f, 0.04f), 0.15f);
        darkGlass = CreateMaterial("Dark Building Glass", new Color(0.035f, 0.13f, 0.19f), 0.82f);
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
            color = colour,
            hideFlags = HideFlags.HideAndDontSave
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
        Transform existing = transform.Find(GeneratedRootName);
        if (existing != null)
        {
            DestroyGeneratedObject(existing.gameObject);
        }
        generatedRoot = null;
    }

    private void DestroyMaterials()
    {
        foreach (Material material in generatedMaterials)
        {
            DestroyGeneratedObject(material);
        }
        generatedMaterials.Clear();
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
