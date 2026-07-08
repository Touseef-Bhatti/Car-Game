using UnityEngine;

[DisallowMultipleComponent]
public sealed class RickshawBotController : MonoBehaviour
{
    private const float KilometresPerHourToMetresPerSecond = 1f / 3.6f;
    private const float MaximumAcceleration = 3.5f;
    private const float MaximumBraking = 28f;
    private const float CollisionSkin = 0.18f;
    private const float RoutePositionGain = 1.35f;
    private const float VelocityResponse = 3.2f;
    private const float MaximumRouteCorrectionSpeed = 5f;
    private const float MaximumYawAcceleration = 9f;

    private Rigidbody botBody;
    private BoxCollider bodyCollider;
    private readonly RaycastHit[] obstacleHits = new RaycastHit[32];
    [SerializeField] private Vector3 roadStart;
    [SerializeField] private Vector3 roadEnd;
    [SerializeField] private Vector3[] roadPoints;
    [SerializeField] private float distanceAlongRoad;
    [SerializeField] private float laneOffset;
    [SerializeField] private float travelDirection;
    [SerializeField] private float targetSpeedMetresPerSecond;
    [SerializeField] private float assignedVehicleMass = 675f;
    [SerializeField] private int botSeed;

    private Vector3 roadDirection;
    private Vector3 roadLeft;
    private float roadLength;
    private float currentSpeedMetresPerSecond;
    private float lateralWander;
    private float targetLateralWander;
    private float nextSteeringChangeTime;
    private System.Random botRandom;
    private bool initialized;
    private float groundClearance;
    private float impactRecoveryRemaining;

    public float TargetSpeedKph => targetSpeedMetresPerSecond * 3.6f;

    public void Initialize(
        Vector3 start,
        Vector3 end,
        float startingProgress,
        float assignedLaneOffset,
        float speedKph,
        bool driveTowardsFinish,
        int randomSeed,
        float vehicleMass = 675f)
    {
        Initialize(
            new[] { start, end },
            startingProgress,
            assignedLaneOffset,
            speedKph,
            driveTowardsFinish,
            randomSeed,
            vehicleMass);
    }

    public void Initialize(
        Vector3[] assignedRoadPoints,
        float startingProgress,
        float assignedLaneOffset,
        float speedKph,
        bool driveTowardsFinish,
        int randomSeed,
        float vehicleMass = 675f)
    {
        if (assignedRoadPoints == null || assignedRoadPoints.Length < 2)
        {
            assignedRoadPoints = new[] { Vector3.zero, Vector3.forward };
        }

        roadPoints = (Vector3[])assignedRoadPoints.Clone();
        roadStart = roadPoints[0];
        roadEnd = roadPoints[roadPoints.Length - 1];
        roadDirection = GetRoadDirection(0f);
        roadLeft = new Vector3(-roadDirection.z, 0f, roadDirection.x);
        roadLength = CalculateRoadLength();
        distanceAlongRoad = Mathf.Clamp01(startingProgress) * roadLength;
        laneOffset = assignedLaneOffset;
        travelDirection = driveTowardsFinish ? 1f : -1f;
        targetSpeedMetresPerSecond = Mathf.Clamp(speedKph, 10f, 180f)
                                      * KilometresPerHourToMetresPerSecond;
        assignedVehicleMass = Mathf.Clamp(vehicleMass, 300f, 3500f);
        currentSpeedMetresPerSecond = targetSpeedMetresPerSecond;
        botSeed = randomSeed;
        botRandom = new System.Random(botSeed);
        targetLateralWander = RandomRange(-0.8f, 0.8f);
        nextSteeringChangeTime = Time.time + RandomRange(2f, 5f);
        initialized = true;

        Vector3 initialPosition = GetRoadPosition(distanceAlongRoad, laneOffset);
        roadDirection = GetRoadDirection(distanceAlongRoad);
        Quaternion initialRotation = Quaternion.LookRotation(
            roadDirection * travelDirection,
            Vector3.up);
        transform.SetPositionAndRotation(initialPosition, initialRotation);

        if (Application.isPlaying)
        {
            ConfigurePhysics();
            botBody.position = initialPosition;
            botBody.rotation = initialRotation;
            botBody.linearVelocity =
                roadDirection * travelDirection * targetSpeedMetresPerSecond;
        }
    }

    private void Awake()
    {
        if (Application.isPlaying)
        {
            ConfigurePhysics();
        }
    }

    private void OnEnable()
    {
        if (!Application.isPlaying
            || targetSpeedMetresPerSecond <= 0.01f
            || Vector3.Distance(roadStart, roadEnd) <= 1f)
        {
            return;
        }

        RestoreRuntimeMovement();
    }

    private void Start()
    {
        if (Application.isPlaying)
        {
            RestoreRuntimeMovement();
        }
    }

    private void FixedUpdate()
    {
        if (botBody == null)
        {
            return;
        }

        if (!initialized)
        {
            roadDirection = Flatten(transform.forward).normalized;
            if (roadDirection.sqrMagnitude < 0.001f)
            {
                roadDirection = Vector3.forward;
            }
            roadLeft = new Vector3(-roadDirection.z, 0f, roadDirection.x);
            roadLength = 1000f;
            travelDirection = 1f;
            if (targetSpeedMetresPerSecond <= 0.01f)
            {
                targetSpeedMetresPerSecond = 8f;
            }
            currentSpeedMetresPerSecond = targetSpeedMetresPerSecond;
            initialized = true;
        }

        float clearRoadFactor = GetClearRoadSpeedFactor();
        float allowedSpeed = targetSpeedMetresPerSecond * clearRoadFactor;
        float speedChangeRate = allowedSpeed < currentSpeedMetresPerSecond
            ? MaximumBraking
            : MaximumAcceleration;
        currentSpeedMetresPerSecond = Mathf.MoveTowards(
            currentSpeedMetresPerSecond,
            allowedSpeed,
            speedChangeRate * Time.fixedDeltaTime);

        Vector3 desiredForward = GetRoadDirection(distanceAlongRoad) * travelDirection;
        float physicalForwardSpeed = Mathf.Max(
            0f,
            Vector3.Dot(Flatten(botBody.linearVelocity), desiredForward));
        float routeTravel = Mathf.Min(
            currentSpeedMetresPerSecond,
            physicalForwardSpeed + MaximumAcceleration * Time.fixedDeltaTime)
            * Time.fixedDeltaTime;
        distanceAlongRoad += routeTravel * travelDirection;
        if (distanceAlongRoad >= roadLength)
        {
            RespawnAtRoadEnd(0f);
            return;
        }
        if (distanceAlongRoad <= 0f)
        {
            RespawnAtRoadEnd(roadLength);
            return;
        }

        roadDirection = GetRoadDirection(distanceAlongRoad);
        Vector3 targetPosition = GetRoadPosition(distanceAlongRoad, laneOffset);
        ApplyDynamicRouteDrive(targetPosition);
    }

    private void RestoreRuntimeMovement()
    {
        EnsureRoadPoints();
        Vector3 roadDelta = roadEnd - roadStart;
        roadLength = CalculateRoadLength();
        if (roadLength <= 1f)
        {
            roadDelta = Vector3.forward;
            roadLength = roadDelta.magnitude;
        }
        if (targetSpeedMetresPerSecond <= 0.01f)
        {
            targetSpeedMetresPerSecond = 8f;
        }

        roadDirection = GetRoadDirection(distanceAlongRoad);
        roadLeft = new Vector3(-roadDirection.z, 0f, roadDirection.x);
        travelDirection = travelDirection >= 0f ? 1f : -1f;
        botRandom = new System.Random(botSeed);
        targetLateralWander = RandomRange(-0.8f, 0.8f);
        nextSteeringChangeTime = Time.time + RandomRange(2f, 5f);
        currentSpeedMetresPerSecond = targetSpeedMetresPerSecond;
        initialized = true;

        ConfigurePhysics();
        Vector3 restoredPosition = GetRoadPosition(distanceAlongRoad, laneOffset);
        Quaternion restoredRotation = Quaternion.LookRotation(
            roadDirection * travelDirection,
            Vector3.up);
        botBody.position = restoredPosition;
        botBody.rotation = restoredRotation;
        botBody.linearVelocity =
            roadDirection * travelDirection * targetSpeedMetresPerSecond;
        botBody.angularVelocity = Vector3.zero;
        botBody.WakeUp();
    }

    private void ApplyDynamicRouteDrive(Vector3 targetPosition)
    {
        Vector3 desiredForward = roadDirection * travelDirection;
        Vector3 planarPositionError = Flatten(targetPosition - botBody.position);
        Vector3 routeCorrection = Vector3.ClampMagnitude(
            planarPositionError * RoutePositionGain,
            MaximumRouteCorrectionSpeed);
        Vector3 desiredVelocity =
            desiredForward * currentSpeedMetresPerSecond + routeCorrection;
        Vector3 planarVelocity = Flatten(botBody.linearVelocity);
        Vector3 requestedAcceleration =
            (desiredVelocity - planarVelocity) * VelocityResponse;
        requestedAcceleration = Vector3.ClampMagnitude(
            requestedAcceleration,
            MaximumBraking);

        float driveAuthority = impactRecoveryRemaining > 0f
            ? Mathf.Lerp(0.18f, 0.7f, 1f - impactRecoveryRemaining / 0.65f)
            : 1f;
        botBody.AddForce(
            requestedAcceleration * driveAuthority,
            ForceMode.Acceleration);

        float yawError = Vector3.SignedAngle(
            transform.forward,
            desiredForward,
            Vector3.up);
        float targetYawSpeed = Mathf.Clamp(yawError * 1.8f, -75f, 75f)
                               * Mathf.Deg2Rad;
        float yawAcceleration = Mathf.Clamp(
            (targetYawSpeed - botBody.angularVelocity.y) * 4f,
            -MaximumYawAcceleration,
            MaximumYawAcceleration);
        botBody.AddTorque(
            Vector3.up * yawAcceleration * driveAuthority,
            ForceMode.Acceleration);

        impactRecoveryRemaining = Mathf.Max(
            0f,
            impactRecoveryRemaining - Time.fixedDeltaTime);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (botBody == null || collision.contactCount == 0)
        {
            return;
        }

        float impactSpeed = collision.impulse.magnitude / Mathf.Max(botBody.mass, 1f);
        if (impactSpeed > 1f)
        {
            impactRecoveryRemaining = Mathf.Lerp(
                0.2f,
                0.65f,
                Mathf.InverseLerp(1f, 10f, impactSpeed));
            currentSpeedMetresPerSecond = Mathf.Min(
                currentSpeedMetresPerSecond,
                Flatten(botBody.linearVelocity).magnitude);
        }
    }

    private float GetClearRoadSpeedFactor()
    {
        Vector3 forward = transform.forward;
        float scanDistance = Mathf.Lerp(
            10f,
            42f,
            Mathf.Clamp01(currentSpeedMetresPerSecond / (140f * KilometresPerHourToMetresPerSecond)));
        float nearestObstacle = FindNearestObstacle(forward, scanDistance);

        if (nearestObstacle == float.MaxValue)
        {
            return 1f;
        }

        float vehicleHalfLength = bodyCollider != null
            ? bodyCollider.size.z * 0.5f
            : 1.4f;
        float stoppingClearance = vehicleHalfLength + 1.2f;
        return Mathf.Clamp01(
            Mathf.InverseLerp(stoppingClearance, scanDistance, nearestObstacle));
    }

    private float GetSafeTravelDistance(float requestedTravel)
    {
        if (requestedTravel <= 0.001f)
        {
            return 0f;
        }

        float nearestObstacle = FindNearestObstacle(
            transform.forward,
            requestedTravel + CollisionSkin);
        if (nearestObstacle == float.MaxValue)
        {
            return requestedTravel;
        }

        return Mathf.Clamp(
            nearestObstacle - CollisionSkin,
            0f,
            requestedTravel);
    }

    private float FindNearestObstacle(Vector3 direction, float distance)
    {
        if (bodyCollider == null || distance <= 0f)
        {
            return float.MaxValue;
        }

        Vector3 scale = transform.lossyScale;
        Vector3 halfExtents = Vector3.Scale(
            bodyCollider.size * 0.46f,
            new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        Vector3 centre = transform.TransformPoint(bodyCollider.center);
        int hitCount = Physics.BoxCastNonAlloc(
            centre,
            halfExtents,
            direction.normalized,
            obstacleHits,
            transform.rotation,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestObstacle = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = obstacleHits[i];
            if (hit.collider == null
                || hit.collider.transform.IsChildOf(transform)
                || hit.collider.isTrigger)
            {
                continue;
            }

            // The cast can lightly touch the road beneath the vehicle. Only
            // surfaces facing the vehicle are driving obstacles.
            if (Vector3.Dot(hit.normal, Vector3.up) > 0.65f)
            {
                continue;
            }

            nearestObstacle = Mathf.Min(nearestObstacle, hit.distance);
        }

        return nearestObstacle;
    }

    private Vector3 GetRoadPosition(float distance, float lateralOffset)
    {
        EnsureRoadPoints();
        float remainingDistance = Mathf.Clamp(distance, 0f, roadLength);
        Vector3 position = roadPoints[0];
        Vector3 direction = roadDirection;

        for (int i = 0; i < roadPoints.Length - 1; i++)
        {
            Vector3 segment = roadPoints[i + 1] - roadPoints[i];
            float segmentLength = segment.magnitude;
            if (remainingDistance <= segmentLength || i == roadPoints.Length - 2)
            {
                direction = segmentLength > 0.001f
                    ? segment / segmentLength
                    : Vector3.forward;
                position = roadPoints[i]
                           + direction * Mathf.Min(remainingDistance, segmentLength);
                break;
            }
            remainingDistance -= segmentLength;
        }

        roadLeft = new Vector3(-direction.z, 0f, direction.x);
        position += roadLeft * lateralOffset;
        position.y = RoadSurfaceHeight();
        return position;
    }

    private Vector3 GetRoadDirection(float distance)
    {
        EnsureRoadPoints();
        float remainingDistance = Mathf.Clamp(distance, 0f, CalculateRoadLength());
        for (int i = 0; i < roadPoints.Length - 1; i++)
        {
            Vector3 segment = roadPoints[i + 1] - roadPoints[i];
            float segmentLength = segment.magnitude;
            if (remainingDistance <= segmentLength || i == roadPoints.Length - 2)
            {
                return segmentLength > 0.001f
                    ? segment / segmentLength
                    : Vector3.forward;
            }
            remainingDistance -= segmentLength;
        }
        return Vector3.forward;
    }

    private float CalculateRoadLength()
    {
        EnsureRoadPoints();
        float length = 0f;
        for (int i = 0; i < roadPoints.Length - 1; i++)
        {
            length += Vector3.Distance(roadPoints[i], roadPoints[i + 1]);
        }
        return length;
    }

    private void EnsureRoadPoints()
    {
        if (roadPoints != null && roadPoints.Length >= 2)
        {
            return;
        }
        roadPoints = new[] { roadStart, roadEnd };
    }

    private void RespawnAtRoadEnd(float newDistance)
    {
        distanceAlongRoad = newDistance;
        roadDirection = GetRoadDirection(newDistance);
        Vector3 position = GetRoadPosition(newDistance, laneOffset);
        Quaternion rotation = Quaternion.LookRotation(
            roadDirection * travelDirection,
            Vector3.up);
        botBody.position = position;
        botBody.rotation = rotation;
        botBody.linearVelocity =
            roadDirection * travelDirection * targetSpeedMetresPerSecond;
        botBody.angularVelocity = Vector3.zero;
    }

    private void ConfigurePhysics()
    {
        if (botBody == null)
        {
            botBody = GetComponent<Rigidbody>();
        }
        if (botBody == null)
        {
            botBody = gameObject.AddComponent<Rigidbody>();
        }

        botBody.isKinematic = false;
        botBody.mass = assignedVehicleMass;
        botBody.useGravity = true;
        botBody.linearDamping = 0.12f;
        botBody.angularDamping = 1.25f;
        botBody.sleepThreshold = 0f;
        botBody.interpolation = RigidbodyInterpolation.Interpolate;
        botBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        botBody.constraints = RigidbodyConstraints.FreezeRotationX
                              | RigidbodyConstraints.FreezeRotationZ;
        botBody.maxDepenetrationVelocity = 8f;
        botBody.maxAngularVelocity = 5f;
        botBody.solverIterations = 10;
        botBody.solverVelocityIterations = 4;
        botBody.centerOfMass = new Vector3(0f, -0.18f, 0f);

        bodyCollider = GetComponent<BoxCollider>();
        if (bodyCollider == null)
        {
            bodyCollider = gameObject.AddComponent<BoxCollider>();
        }
        bodyCollider.enabled = true;
        bodyCollider.isTrigger = false;

        // Imported vehicle prefabs often contain overlapping mesh/wheel
        // colliders. A single chassis box gives every bot one predictable,
        // solid collision shape.
        Collider[] importedColliders = GetComponentsInChildren<Collider>(true);
        foreach (Collider importedCollider in importedColliders)
        {
            if (importedCollider != bodyCollider)
            {
                importedCollider.enabled = false;
            }
        }

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            bodyCollider.center = new Vector3(0f, 0.9f, 0f);
            bodyCollider.size = new Vector3(1.35f, 1.8f, 2.7f);
            return;
        }

        Bounds localBounds = new Bounds(
            transform.InverseTransformPoint(renderers[0].bounds.center),
            Vector3.zero);
        for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
        {
            Bounds rendererBounds = renderers[rendererIndex].bounds;
            Vector3 minimum = rendererBounds.min;
            Vector3 maximum = rendererBounds.max;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 worldCorner = new Vector3(
                    (corner & 1) == 0 ? minimum.x : maximum.x,
                    (corner & 2) == 0 ? minimum.y : maximum.y,
                    (corner & 4) == 0 ? minimum.z : maximum.z);
                localBounds.Encapsulate(transform.InverseTransformPoint(worldCorner));
            }
        }

        Vector3 localSize = localBounds.size;
        bool isLargeVehicle = assignedVehicleMass > 1000f;
        Vector3 minimumSize = isLargeVehicle
            ? new Vector3(1.45f, 1.05f, 3.45f)
            : new Vector3(0.95f, 1.15f, 2.05f);
        Vector3 maximumSize = isLargeVehicle
            ? new Vector3(1.95f, 1.55f, 4.15f)
            : new Vector3(1.35f, 1.65f, 2.75f);
        Vector3 fittedSize = new Vector3(
            Mathf.Clamp(Mathf.Abs(localSize.x) * 0.82f, minimumSize.x, maximumSize.x),
            Mathf.Clamp(Mathf.Abs(localSize.y) * 0.86f, minimumSize.y, maximumSize.y),
            Mathf.Clamp(Mathf.Abs(localSize.z) * 0.86f, minimumSize.z, maximumSize.z));
        bodyCollider.center = new Vector3(
            Mathf.Clamp(localBounds.center.x, -0.18f, 0.18f),
            Mathf.Clamp(
                localBounds.center.y,
                fittedSize.y * 0.42f,
                fittedSize.y * 0.62f),
            Mathf.Clamp(localBounds.center.z, -0.25f, 0.25f));
        bodyCollider.size = new Vector3(
            fittedSize.x,
            fittedSize.y,
            fittedSize.z);
        groundClearance = Mathf.Max(
            0.08f,
            bodyCollider.size.y * 0.5f - bodyCollider.center.y + 0.1f);
    }

    private float RoadSurfaceHeight()
    {
        return 0.20f + groundClearance;
    }

    private static Vector3 Flatten(Vector3 value)
    {
        return new Vector3(value.x, 0f, value.z);
    }

    private float RandomRange(float minimum, float maximum)
    {
        if (botRandom == null)
        {
            return minimum;
        }
        return Mathf.Lerp(minimum, maximum, (float)botRandom.NextDouble());
    }
}
