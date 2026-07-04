using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class PhysicsCarController : MonoBehaviour
{
    [Header("Imported car")]
    [SerializeField] private Object carModelPrefab;
    [SerializeField] private float displayedCarLength = 4.8f;

    [Header("Driving")]
    [SerializeField] private float maximumSpeedKph = 175f;
    [SerializeField] private float maximumMotorTorque = 620f;
    [SerializeField] private float maximumBrakeTorque = 3200f;
    [SerializeField] private float handbrakeTorque = 5200f;
    [SerializeField] private float maximumSteeringAngle = 31f;
    [SerializeField] private float groundedDriveForce = 11500f;
    [SerializeField] private float groundedSteeringTorque = 5200f;

    [Header("Physics")]
    [SerializeField] private float vehicleMass = 1850f;
    [SerializeField] private float suspensionDistance = 0.24f;
    [SerializeField] private float antiRollForce = 8500f;
    [SerializeField] private float aerodynamicDownforce = 38f;

    [Header("Game")]
    [SerializeField] private float requiredTimeSeconds = 180f;
    [SerializeField] private float finishRadiusMetres = 28f;

    private readonly List<WheelData> wheels = new List<WheelData>();
    private Rigidbody carBody;
    private Transform modelHolder;
    private float steeringInput;
    private float driveInput;
    private bool handbrakeInput;
    private float elapsedTime;
    private bool raceFinished;
    private bool raceWon;
    private GUIStyle hudStyle;
    private GUIStyle resultStyle;

    public float SpeedKph => carBody == null ? 0f : carBody.linearVelocity.magnitude * 3.6f;

    private sealed class WheelData
    {
        public WheelCollider Collider;
        public Transform Visual;
        public Quaternion VisualRotationOffset;
        public bool Steers;
        public bool IsRear;
    }

    private void OnEnable()
    {
        if (!Application.isPlaying)
        {
            BuildImportedCar();
        }
    }

    private void Awake()
    {
        if (!Application.isPlaying)
        {
            BuildImportedCar();
            return;
        }

        gameObject.tag = "Player";
        carBody = GetComponent<Rigidbody>();
        if (carBody == null)
        {
            carBody = gameObject.AddComponent<Rigidbody>();
        }
        ConfigureRigidbody();
        BuildImportedCar();
        BuildWheelPhysics();
        BuildChassisCollider();
    }

    private void Update()
    {
        if (!Application.isPlaying || carBody == null)
        {
            return;
        }

        ReadInput();

        if (!raceFinished)
        {
            elapsedTime += Time.deltaTime;
            float distanceToFinish = Vector3.Distance(
                Flatten(transform.position),
                Flatten(ProceduralDrivingCity.FinishPosition));

            if (distanceToFinish <= finishRadiusMetres)
            {
                raceFinished = true;
                raceWon = elapsedTime <= requiredTimeSeconds;
            }
            else if (elapsedTime >= requiredTimeSeconds)
            {
                raceFinished = true;
                raceWon = false;
            }
        }

        if (WasResetPressed())
        {
            ResetRace();
        }
    }

    private void FixedUpdate()
    {
        if (!Application.isPlaying || carBody == null || wheels.Count < 4)
        {
            return;
        }

        ApplySteering();
        ApplyDriveAndBrakes();
        ApplyGroundedBodyTraction();
        ApplyAntiRoll(wheels[0].Collider, wheels[1].Collider);
        ApplyAntiRoll(wheels[2].Collider, wheels[3].Collider);
        carBody.AddForce(-transform.up * (SpeedKph * aerodynamicDownforce), ForceMode.Force);

        if (transform.position.y < -2f)
        {
            ResetCarPose();
        }
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        UpdateWheelVisuals();
    }

    private void ConfigureRigidbody()
    {
        carBody.mass = vehicleMass;
        carBody.linearDamping = 0.025f;
        carBody.angularDamping = 0.42f;
        carBody.interpolation = RigidbodyInterpolation.Interpolate;
        carBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        carBody.centerOfMass = new Vector3(0f, -0.38f, 0.06f);
        carBody.isKinematic = false;
        carBody.useGravity = true;
        carBody.maxDepenetrationVelocity = 12f;
        carBody.WakeUp();
    }

    private void BuildImportedCar()
    {
        modelHolder = transform.Find("Range Rover Visual Model");
        if (modelHolder == null)
        {
            modelHolder = new GameObject("Range Rover Visual Model").transform;
            modelHolder.gameObject.hideFlags = HideFlags.DontSaveInEditor;
            modelHolder.SetParent(transform, false);
        }

        modelHolder.localPosition = Vector3.zero;
        modelHolder.localRotation = Quaternion.identity;
        modelHolder.localScale = Vector3.one;

        if (carModelPrefab == null)
        {
            Debug.LogError("No FBX car model is assigned to the player car.", this);
            return;
        }

        GameObject model;
        if (modelHolder.childCount > 0)
        {
            model = modelHolder.GetChild(0).gameObject;
        }
        else
        {
            Object importedInstance = Instantiate(carModelPrefab, modelHolder);
            model = importedInstance as GameObject;
            if (model == null && importedInstance is Component importedComponent)
            {
                model = importedComponent.gameObject;
            }
            if (model == null)
            {
                Debug.LogError(
                    "The assigned car FBX reference is not its root GameObject. "
                    + "The editor reference repair will correct it automatically.",
                    this);
                DestroyGeneratedObject(importedInstance);
                return;
            }
        }
        model.name = carModelPrefab.name;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;

        foreach (Camera importedCamera in model.GetComponentsInChildren<Camera>(true))
        {
            importedCamera.enabled = false;
        }
        foreach (Light importedLight in model.GetComponentsInChildren<Light>(true))
        {
            importedLight.enabled = false;
        }

        Bounds bounds = CalculateRendererBounds(modelHolder);
        if (bounds.size.x > bounds.size.z)
        {
            modelHolder.localRotation = Quaternion.Euler(0f, 90f, 0f);
            bounds = CalculateRendererBounds(modelHolder);
        }

        float scale = displayedCarLength / Mathf.Max(bounds.size.z, 0.01f);
        modelHolder.localScale = Vector3.one * scale;
        CentreModelOverChassis();

        Transform importedFront = FindChildByName(modelHolder, "FL Wheel");
        Transform importedRear = FindChildByName(modelHolder, "BL Wheel");
        if (importedFront != null && importedRear != null)
        {
            float frontZ = transform.InverseTransformPoint(importedFront.position).z;
            float rearZ = transform.InverseTransformPoint(importedRear.position).z;
            if (frontZ < rearZ)
            {
                modelHolder.localRotation *= Quaternion.Euler(0f, 180f, 0f);
                CentreModelOverChassis();
            }
        }
    }

    private void BuildWheelPhysics()
    {
        Transform frontLeft = FindChildByName(modelHolder, "FL Wheel");
        Transform frontRight = FindChildByName(modelHolder, "FR Wheel");
        Transform rearLeft = FindChildByName(modelHolder, "BL Wheel");
        Transform rearRight = FindChildByName(modelHolder, "BR Wheel");

        EnsureLeftRightOrder(ref frontLeft, ref frontRight);
        EnsureLeftRightOrder(ref rearLeft, ref rearRight);

        CreateWheel("Front Left Physics", frontLeft, new Vector3(-0.83f, -0.28f, 1.48f), true, false);
        CreateWheel("Front Right Physics", frontRight, new Vector3(0.83f, -0.28f, 1.48f), true, false);
        CreateWheel("Rear Left Physics", rearLeft, new Vector3(-0.83f, -0.28f, -1.43f), false, true);
        CreateWheel("Rear Right Physics", rearRight, new Vector3(0.83f, -0.28f, -1.43f), false, true);
    }

    private void CreateWheel(
        string wheelName,
        Transform visual,
        Vector3 fallbackPosition,
        bool steers,
        bool isRear)
    {
        var wheelObject = new GameObject(wheelName);
        wheelObject.transform.SetParent(transform, false);

        Vector3 localPosition = visual != null
            ? transform.InverseTransformPoint(CalculateRendererBounds(visual).center)
            : fallbackPosition;
        localPosition.x = Mathf.Clamp(localPosition.x, -1.05f, 1.05f);
        localPosition.y = Mathf.Clamp(localPosition.y, -0.4f, 0.05f);
        localPosition.z = Mathf.Clamp(localPosition.z, -1.7f, 1.7f);
        wheelObject.transform.localPosition = localPosition;

        WheelCollider wheelCollider = wheelObject.AddComponent<WheelCollider>();
        wheelCollider.radius = visual != null
            ? Mathf.Clamp(CalculateRendererBounds(visual).extents.y, 0.30f, 0.48f)
            : 0.38f;
        wheelCollider.mass = 32f;
        wheelCollider.suspensionDistance = suspensionDistance;
        wheelCollider.forceAppPointDistance = 0.12f;

        JointSpring spring = wheelCollider.suspensionSpring;
        spring.spring = 42000f;
        spring.damper = 5600f;
        spring.targetPosition = 0.52f;
        wheelCollider.suspensionSpring = spring;

        WheelFrictionCurve forwardFriction = wheelCollider.forwardFriction;
        forwardFriction.extremumSlip = 0.38f;
        forwardFriction.extremumValue = 1.15f;
        forwardFriction.asymptoteSlip = 0.82f;
        forwardFriction.asymptoteValue = 0.82f;
        forwardFriction.stiffness = 1.45f;
        wheelCollider.forwardFriction = forwardFriction;

        WheelFrictionCurve sidewaysFriction = wheelCollider.sidewaysFriction;
        sidewaysFriction.extremumSlip = 0.22f;
        sidewaysFriction.extremumValue = 1.2f;
        sidewaysFriction.asymptoteSlip = 0.52f;
        sidewaysFriction.asymptoteValue = 0.86f;
        sidewaysFriction.stiffness = isRear ? 1.55f : 1.42f;
        wheelCollider.sidewaysFriction = sidewaysFriction;
        wheelCollider.ConfigureVehicleSubsteps(5f, 12, 15);

        wheels.Add(new WheelData
        {
            Collider = wheelCollider,
            Visual = visual,
            VisualRotationOffset = visual != null
                ? Quaternion.Inverse(wheelObject.transform.rotation) * visual.rotation
                : Quaternion.identity,
            Steers = steers,
            IsRear = isRear
        });
    }

    private void CentreModelOverChassis()
    {
        Bounds bounds = CalculateRendererBounds(modelHolder);
        Vector3 centreLocal = transform.InverseTransformPoint(bounds.center);
        float modelBottomLocal = bounds.min.y - transform.position.y;
        modelHolder.localPosition += new Vector3(
            -centreLocal.x,
            -0.62f - modelBottomLocal,
            -centreLocal.z);
    }

    private void EnsureLeftRightOrder(ref Transform left, ref Transform right)
    {
        if (left == null || right == null)
        {
            return;
        }

        float leftX = transform.InverseTransformPoint(left.position).x;
        float rightX = transform.InverseTransformPoint(right.position).x;
        if (leftX > rightX)
        {
            (left, right) = (right, left);
        }
    }

    private void BuildChassisCollider()
    {
        BoxCollider chassis = GetComponent<BoxCollider>();
        if (chassis == null)
        {
            chassis = gameObject.AddComponent<BoxCollider>();
        }
        chassis.center = new Vector3(0f, 0.08f, 0f);
        chassis.size = new Vector3(1.92f, 1.22f, 4.5f);
        chassis.isTrigger = false;
    }

    private void ReadInput()
    {
        float keyboardSteer = 0f;
        float keyboardDrive = 0f;
        bool keyboardHandbrake = false;

        if (Keyboard.current != null)
        {
            keyboardSteer = (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed ? 1f : 0f)
                            - (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed ? 1f : 0f);
            keyboardDrive = (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed ? 1f : 0f)
                            - (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed ? 1f : 0f);
            keyboardHandbrake = Keyboard.current.spaceKey.isPressed;
        }

        float gamepadSteer = 0f;
        float gamepadDrive = 0f;
        bool gamepadHandbrake = false;
        if (Gamepad.current != null)
        {
            gamepadSteer = Gamepad.current.leftStick.x.ReadValue();
            gamepadDrive = Gamepad.current.rightTrigger.ReadValue()
                           - Gamepad.current.leftTrigger.ReadValue();
            gamepadHandbrake = Gamepad.current.buttonSouth.isPressed;
        }

        steeringInput = Mathf.Abs(gamepadSteer) > Mathf.Abs(keyboardSteer)
            ? gamepadSteer
            : keyboardSteer;
        driveInput = Mathf.Abs(gamepadDrive) > Mathf.Abs(keyboardDrive)
            ? gamepadDrive
            : keyboardDrive;
        handbrakeInput = keyboardHandbrake || gamepadHandbrake;
    }

    private void ApplySteering()
    {
        float speedFactor = Mathf.InverseLerp(0f, maximumSpeedKph, SpeedKph);
        float steeringLimit = Mathf.Lerp(maximumSteeringAngle, 9f, speedFactor);
        float steeringAngle = steeringInput * steeringLimit;

        foreach (WheelData wheel in wheels)
        {
            if (wheel.Steers)
            {
                wheel.Collider.steerAngle = steeringAngle;
            }
        }
    }

    private void ApplyDriveAndBrakes()
    {
        float localForwardSpeed = transform.InverseTransformDirection(carBody.linearVelocity).z;
        bool brakingToChangeDirection =
            (driveInput < -0.05f && localForwardSpeed > 1.5f)
            || (driveInput > 0.05f && localForwardSpeed < -1.5f);
        float speedLimiter = Mathf.Clamp01(1f - SpeedKph / maximumSpeedKph);
        float motorTorque = brakingToChangeDirection || raceFinished
            ? 0f
            : driveInput * maximumMotorTorque * Mathf.Max(0.18f, speedLimiter);
        float footBrake = brakingToChangeDirection || raceFinished ? maximumBrakeTorque : 0f;

        foreach (WheelData wheel in wheels)
        {
            wheel.Collider.motorTorque = motorTorque;
            wheel.Collider.brakeTorque = footBrake
                                         + (handbrakeInput && wheel.IsRear ? handbrakeTorque : 0f);
        }
    }

    private void ApplyGroundedBodyTraction()
    {
        if (!HasGroundSupport())
        {
            return;
        }

        float localForwardSpeed = transform.InverseTransformDirection(carBody.linearVelocity).z;
        float speedLimit = driveInput >= 0f ? maximumSpeedKph : maximumSpeedKph * 0.35f;
        bool belowSpeedLimit = SpeedKph < speedLimit
                               || Mathf.Sign(driveInput) != Mathf.Sign(localForwardSpeed);

        if (Mathf.Abs(driveInput) > 0.01f && belowSpeedLimit && !raceFinished)
        {
            float reverseScale = driveInput < 0f ? 0.58f : 1f;
            carBody.AddForce(
                transform.forward * (driveInput * groundedDriveForce * reverseScale),
                ForceMode.Force);
            carBody.WakeUp();
        }

        float steeringSpeedFactor = Mathf.Clamp01(Mathf.Abs(localForwardSpeed) / 4f);
        if (steeringSpeedFactor > 0f && Mathf.Abs(steeringInput) > 0.01f)
        {
            float travelDirection = localForwardSpeed >= 0f ? 1f : -1f;
            carBody.AddTorque(
                transform.up
                * (steeringInput * groundedSteeringTorque * steeringSpeedFactor * travelDirection),
                ForceMode.Force);
        }
    }

    private bool HasGroundSupport()
    {
        RaycastHit[] hits = Physics.SphereCastAll(
            transform.position + transform.up * 0.25f,
            0.34f,
            -transform.up,
            1.8f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        foreach (RaycastHit hit in hits)
        {
            if (!hit.collider.transform.IsChildOf(transform))
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyAntiRoll(WheelCollider leftWheel, WheelCollider rightWheel)
    {
        float leftTravel = 1f;
        float rightTravel = 1f;
        bool leftGrounded = leftWheel.GetGroundHit(out WheelHit leftHit);
        bool rightGrounded = rightWheel.GetGroundHit(out WheelHit rightHit);

        if (leftGrounded)
        {
            leftTravel = (-leftWheel.transform.InverseTransformPoint(leftHit.point).y - leftWheel.radius)
                         / leftWheel.suspensionDistance;
        }
        if (rightGrounded)
        {
            rightTravel = (-rightWheel.transform.InverseTransformPoint(rightHit.point).y - rightWheel.radius)
                          / rightWheel.suspensionDistance;
        }

        float force = (leftTravel - rightTravel) * antiRollForce;
        if (leftGrounded)
        {
            carBody.AddForceAtPosition(leftWheel.transform.up * -force, leftWheel.transform.position);
        }
        if (rightGrounded)
        {
            carBody.AddForceAtPosition(rightWheel.transform.up * force, rightWheel.transform.position);
        }
    }

    private void UpdateWheelVisuals()
    {
        foreach (WheelData wheel in wheels)
        {
            if (wheel.Visual == null)
            {
                continue;
            }

            wheel.Collider.GetWorldPose(out Vector3 position, out Quaternion rotation);
            wheel.Visual.position = position;
            wheel.Visual.rotation = rotation * wheel.VisualRotationOffset;
        }
    }

    private bool WasResetPressed()
    {
        return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
    }

    private void ResetRace()
    {
        elapsedTime = 0f;
        raceFinished = false;
        raceWon = false;
        ResetCarPose();
    }

    private void ResetCarPose()
    {
        carBody.linearVelocity = Vector3.zero;
        carBody.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(
            ProceduralDrivingCity.StartPosition + Vector3.up * 1.15f,
            Quaternion.Euler(0f, 20f, 0f));
    }

    private void OnGUI()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        EnsureGuiStyles();
        float distance = Vector3.Distance(
            Flatten(transform.position),
            Flatten(ProceduralDrivingCity.FinishPosition));
        string remainingTime = Mathf.Max(0f, requiredTimeSeconds - elapsedTime).ToString("0.0");

        GUI.Label(
            new Rect(24f, 22f, 560f, 160f),
            "SPEED  " + SpeedKph.ToString("000") + " km/h"
            + "\nTIME   " + remainingTime + " s"
            + "\nFINISH " + distance.ToString("0") + " m"
            + "\nINPUT  Drive " + driveInput.ToString("0.0")
            + "  Steer " + steeringInput.ToString("0.0")
            + "\nWASD / Arrows: Drive   Space: Handbrake   R: Restart",
            hudStyle);

        if (raceFinished)
        {
            string result = raceWon
                ? "FINISH REACHED\nTime: " + elapsedTime.ToString("0.00") + " seconds"
                : "TIME EXPIRED";
            GUI.Label(
                new Rect(Screen.width * 0.5f - 280f, Screen.height * 0.5f - 90f, 560f, 180f),
                result + "\nPress R to restart",
                resultStyle);
        }
    }

    private void EnsureGuiStyles()
    {
        if (hudStyle != null)
        {
            return;
        }

        hudStyle = new GUIStyle(GUI.skin.box)
        {
            fontSize = 20,
            alignment = TextAnchor.UpperLeft,
            normal = { textColor = Color.white },
            padding = new RectOffset(14, 14, 10, 10)
        };
        resultStyle = new GUIStyle(GUI.skin.box)
        {
            fontSize = 30,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.white }
        };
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

    private static Transform FindChildByName(Transform root, string childName)
    {
        if (root == null)
        {
            return null;
        }

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.Equals(childName, System.StringComparison.OrdinalIgnoreCase))
            {
                return child;
            }
        }
        return null;
    }

    private static Vector3 Flatten(Vector3 value)
    {
        return new Vector3(value.x, 0f, value.z);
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
