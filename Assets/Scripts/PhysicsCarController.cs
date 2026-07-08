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
    [SerializeField] private float collisionDriveRecoverySeconds = 0.45f;

    [Header("Game")]
    [SerializeField] private float requiredTimeSeconds = 180f;
    [SerializeField] private float finishRadiusMetres = 28f;

    [Header("Audio")]
    [SerializeField] private AudioClip carStartSound;
    [SerializeField] private AudioClip carHornSound;
    [SerializeField] private AudioClip driftSound;
    [SerializeField] private float carStartVolume = 1f;
    [SerializeField] private float hornVolume = 1f;
    [SerializeField] private float driftVolume = 1f;
    [SerializeField] private float driftSoundMinimumSpeedKph = 100f;
    [SerializeField] private float driftSoundCooldownSeconds = 0.65f;

    private readonly List<WheelData> wheels = new List<WheelData>();
    private Rigidbody carBody;
    private AudioSource gameplayAudioSource;
    private Transform modelHolder;
    private float steeringInput;
    private float driveInput;
    private bool handbrakeInput;
    private float elapsedTime;
    private bool raceStarted;
    private bool raceFinished;
    private bool raceWon;
    private float collisionRecoveryRemaining;
    private float collisionDriveScale = 1f;
    private float lastDriftSoundTime = -999f;
    private GUIStyle hudStyle;
    private GUIStyle resultStyle;
    private GUIStyle startPromptStyle;
    private GUIStyle gaugeValueStyle;
    private GUIStyle gaugeUnitStyle;
    private GUIStyle gaugeCaptionStyle;
    private GUIStyle countdownStyle;
    private GUIStyle directionDistanceStyle;
    private Texture2D gaugeFaceTexture;
    private Texture2D finishArrowTexture;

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
        EnsureAudioSource();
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

        if (WasStartPressed())
        {
            StartRace();
        }

        if (WasResetPressed())
        {
            ResetRace();
            return;
        }

        if (!raceStarted)
        {
            ClearDrivingInput();
            return;
        }

        ReadInput();
        HandleDriftSoundInput();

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
    }

    private void FixedUpdate()
    {
        if (!Application.isPlaying || carBody == null || wheels.Count < 4)
        {
            return;
        }

        if (!raceStarted)
        {
            HoldCarUntilStart();
            return;
        }

        ApplySteering();
        ApplyDriveAndBrakes();
        ApplyGroundedBodyTraction();
        ApplyAntiRoll(wheels[0].Collider, wheels[1].Collider);
        ApplyAntiRoll(wheels[2].Collider, wheels[3].Collider);
        carBody.AddForce(-transform.up * (SpeedKph * aerodynamicDownforce), ForceMode.Force);
        UpdateCollisionRecovery();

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

    private void EnsureAudioSource()
    {
        gameplayAudioSource = GetComponent<AudioSource>();
        if (gameplayAudioSource == null)
        {
            gameplayAudioSource = gameObject.AddComponent<AudioSource>();
        }

        gameplayAudioSource.playOnAwake = false;
        gameplayAudioSource.spatialBlend = 0.35f;
        gameplayAudioSource.rolloffMode = AudioRolloffMode.Linear;
        gameplayAudioSource.minDistance = 8f;
        gameplayAudioSource.maxDistance = 70f;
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
        carBody.maxAngularVelocity = 7f;
        carBody.solverIterations = 12;
        carBody.solverVelocityIterations = 4;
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
        chassis.center = new Vector3(0f, 0.02f, 0f);
        chassis.size = new Vector3(
            Mathf.Clamp(displayedCarLength * 0.36f, 1.62f, 1.78f),
            1.05f,
            Mathf.Clamp(displayedCarLength * 0.88f, 3.8f, 4.25f));
        chassis.isTrigger = false;

        // Keep the authored WheelColliders, but remove unpredictable imported
        // mesh/wheel collision shapes from the rigidbody compound.
        foreach (Collider childCollider in GetComponentsInChildren<Collider>(true))
        {
            if (childCollider != chassis && !(childCollider is WheelCollider))
            {
                childCollider.enabled = false;
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!Application.isPlaying || carBody == null || collision.contactCount == 0)
        {
            return;
        }

        float impactSpeed = collision.impulse.magnitude / Mathf.Max(carBody.mass, 1f);
        if (impactSpeed < 1.25f)
        {
            return;
        }

        // Briefly stop the drive assist from immediately cancelling the
        // momentum transfer produced by a real impact.
        float impactStrength = Mathf.InverseLerp(1.25f, 12f, impactSpeed);
        collisionDriveScale = Mathf.Lerp(0.72f, 0.12f, impactStrength);
        collisionRecoveryRemaining = Mathf.Lerp(
            collisionDriveRecoverySeconds * 0.45f,
            collisionDriveRecoverySeconds,
            impactStrength);
    }

    private void UpdateCollisionRecovery()
    {
        if (collisionRecoveryRemaining <= 0f)
        {
            collisionDriveScale = 1f;
            return;
        }

        collisionRecoveryRemaining = Mathf.Max(
            0f,
            collisionRecoveryRemaining - Time.fixedDeltaTime);
        float recoveryRate = 1f / Mathf.Max(collisionDriveRecoverySeconds, 0.05f);
        collisionDriveScale = Mathf.MoveTowards(
            collisionDriveScale,
            1f,
            recoveryRate * Time.fixedDeltaTime);
    }

    private void StartRace()
    {
        if (raceStarted)
        {
            return;
        }

        raceStarted = true;
        elapsedTime = 0f;
        raceFinished = false;
        raceWon = false;
        PlayOneShot(carStartSound, carStartVolume);
        PlayOneShot(carHornSound, hornVolume);
        carBody.WakeUp();
    }

    private void HandleDriftSoundInput()
    {
        if (!WasDriftSoundPressed()
            || SpeedKph <= driftSoundMinimumSpeedKph
            || Time.time - lastDriftSoundTime < driftSoundCooldownSeconds)
        {
            return;
        }

        PlayOneShot(driftSound, driftVolume);
        lastDriftSoundTime = Time.time;
    }

    private void PlayOneShot(AudioClip clip, float volume)
    {
        if (clip == null)
        {
            return;
        }

        if (gameplayAudioSource == null)
        {
            EnsureAudioSource();
        }

        gameplayAudioSource.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    private void ClearDrivingInput()
    {
        steeringInput = 0f;
        driveInput = 0f;
        handbrakeInput = false;
    }

    private void HoldCarUntilStart()
    {
        ClearDrivingInput();
        carBody.linearVelocity = Vector3.zero;
        carBody.angularVelocity = Vector3.zero;

        foreach (WheelData wheel in wheels)
        {
            wheel.Collider.motorTorque = 0f;
            wheel.Collider.brakeTorque = maximumBrakeTorque;
        }

        carBody.Sleep();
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
            : driveInput
              * maximumMotorTorque
              * Mathf.Max(0.18f, speedLimiter)
              * collisionDriveScale;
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
                transform.forward
                * (driveInput * groundedDriveForce * reverseScale * collisionDriveScale),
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

    private bool WasStartPressed()
    {
        return Keyboard.current != null
               && (Keyboard.current.enterKey.wasPressedThisFrame
                   || Keyboard.current.numpadEnterKey.wasPressedThisFrame);
    }

    private bool WasDriftSoundPressed()
    {
        return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
    }

    private void ResetRace()
    {
        elapsedTime = 0f;
        raceStarted = false;
        raceFinished = false;
        raceWon = false;
        lastDriftSoundTime = -999f;
        ClearDrivingInput();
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
        if (!raceStarted)
        {
            DrawStartPrompt();
            return;
        }

        float distance = Vector3.Distance(
            Flatten(transform.position),
            Flatten(ProceduralDrivingCity.FinishPosition));
        string remainingTime = Mathf.Max(0f, requiredTimeSeconds - elapsedTime).ToString("0.0");

        float speedometerSize = Mathf.Clamp(Screen.height * 0.22f, 170f, 230f);
        float margin = Mathf.Clamp(Screen.width * 0.014f, 18f, 30f);
        Rect speedometerRect = new Rect(
            Screen.width - speedometerSize - margin,
            Screen.height - speedometerSize - margin,
            speedometerSize,
            speedometerSize);

        DrawDashboardGauge(
            speedometerRect,
            Mathf.Clamp01(SpeedKph / maximumSpeedKph),
            SpeedKph.ToString("000"),
            "KM/H",
            "SPEED",
            true);
        DrawCountdownAndFinishDirection(remainingTime, distance);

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

    private void DrawStartPrompt()
    {
        float buttonWidth = Mathf.Clamp(Screen.width * 0.34f, 300f, 520f);
        float buttonHeight = Mathf.Clamp(Screen.height * 0.095f, 62f, 86f);
        Rect buttonRect = new Rect(
            Screen.width * 0.5f - buttonWidth * 0.5f,
            Screen.height * 0.5f - buttonHeight * 0.5f,
            buttonWidth,
            buttonHeight);

        if (GUI.Button(buttonRect, "PRESS ENTER TO START", startPromptStyle))
        {
            StartRace();
        }
    }

    private void DrawCountdownAndFinishDirection(string remainingTime, float distance)
    {
        float remainingRatio = Mathf.Clamp01(
            (requiredTimeSeconds - elapsedTime) / Mathf.Max(requiredTimeSeconds, 0.01f));
        Color timerColour = Color.Lerp(
            new Color(1f, 0.08f, 0.04f, 1f),
            new Color(0.12f, 1f, 0.24f, 1f),
            remainingRatio);
        if (remainingRatio < 0.12f)
        {
            timerColour *= Mathf.Lerp(0.58f, 1f, Mathf.PingPong(Time.time * 3f, 1f));
            timerColour.a = 1f;
        }

        countdownStyle.normal.textColor = timerColour;
        GUI.Label(
            new Rect(Screen.width * 0.5f - 150f, 18f, 300f, 48f),
            "TIME  " + remainingTime + " s",
            countdownStyle);

        Vector3 directionToFinish = Flatten(ProceduralDrivingCity.FinishPosition - transform.position);
        float directionAngle = directionToFinish.sqrMagnitude > 0.01f
            ? Vector3.SignedAngle(Flatten(transform.forward), directionToFinish, Vector3.up)
            : 0f;
        Rect arrowRect = new Rect(Screen.width * 0.5f - 18f, 70f, 36f, 36f);

        Matrix4x4 previousMatrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(directionAngle, arrowRect.center);
        GUI.DrawTexture(arrowRect, finishArrowTexture, ScaleMode.StretchToFill, true);
        GUI.matrix = previousMatrix;

        GUI.Label(
            new Rect(Screen.width * 0.5f - 90f, 105f, 180f, 24f),
            "FINISH  " + distance.ToString("0") + " m",
            directionDistanceStyle);
    }

    private void DrawDashboardGauge(
        Rect rect,
        float progress,
        string value,
        string unit,
        string caption,
        bool drawTicks)
    {
        GUI.DrawTexture(rect, gaugeFaceTexture, ScaleMode.StretchToFill, true);
        Vector2 centre = rect.center;
        float radius = rect.width * 0.5f;

        if (drawTicks)
        {
            for (int tick = 0; tick <= 10; tick++)
            {
                float angle = Mathf.Lerp(-130f, 130f, tick / 10f);
                float radians = angle * Mathf.Deg2Rad;
                Vector2 tickCentre = centre + new Vector2(
                    Mathf.Sin(radians),
                    -Mathf.Cos(radians)) * radius * 0.78f;
                float tickSize = tick % 5 == 0 ? 6f : 3f;
                Color previousColour = GUI.color;
                GUI.color = tick >= 8
                    ? new Color(1f, 0.25f, 0.12f, 1f)
                    : new Color(0.76f, 0.86f, 0.9f, 0.95f);
                GUI.DrawTexture(
                    new Rect(
                        tickCentre.x - tickSize * 0.5f,
                        tickCentre.y - tickSize * 0.5f,
                        tickSize,
                        tickSize),
                    Texture2D.whiteTexture);
                GUI.color = previousColour;
            }
        }

        float needleAngle = Mathf.Lerp(-130f, 130f, Mathf.Clamp01(progress));
        Matrix4x4 previousMatrix = GUI.matrix;
        Color oldColour = GUI.color;
        GUIUtility.RotateAroundPivot(needleAngle, centre);
        GUI.color = new Color(1f, 0.17f, 0.08f, 1f);
        GUI.DrawTexture(
            new Rect(centre.x - 1.8f, centre.y - radius * 0.68f, 3.6f, radius * 0.69f),
            Texture2D.whiteTexture);
        GUI.matrix = previousMatrix;
        GUI.color = oldColour;

        GUI.DrawTexture(
            new Rect(centre.x - 6f, centre.y - 6f, 12f, 12f),
            gaugeFaceTexture,
            ScaleMode.StretchToFill,
            true);

        gaugeCaptionStyle.fontSize = Mathf.RoundToInt(rect.width * 0.09f);
        gaugeValueStyle.fontSize = Mathf.RoundToInt(rect.width * (drawTicks ? 0.22f : 0.20f));
        gaugeUnitStyle.fontSize = Mathf.RoundToInt(rect.width * 0.075f);
        GUI.Label(
            new Rect(rect.x, rect.y + rect.height * 0.20f, rect.width, rect.height * 0.16f),
            caption,
            gaugeCaptionStyle);
        GUI.Label(
            new Rect(rect.x, rect.y + rect.height * 0.49f, rect.width, rect.height * 0.24f),
            value,
            gaugeValueStyle);
        GUI.Label(
            new Rect(rect.x, rect.y + rect.height * 0.70f, rect.width, rect.height * 0.12f),
            unit,
            gaugeUnitStyle);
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
        startPromptStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 30,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.white },
            hover = { textColor = Color.white },
            active = { textColor = new Color(0.08f, 1f, 0.82f, 1f) },
            padding = new RectOffset(18, 18, 12, 12)
        };
        gaugeCaptionStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(0.55f, 0.68f, 0.74f, 1f) }
        };
        gaugeValueStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };
        gaugeUnitStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(0.72f, 0.8f, 0.84f, 1f) }
        };
        countdownStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 28,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.green }
        };
        directionDistanceStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.white }
        };
        gaugeFaceTexture = CreateGaugeFaceTexture();
        finishArrowTexture = CreateConcaveArrowTexture();
    }

    private static Texture2D CreateConcaveArrowTexture()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Concave Finish Direction Arrow",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[size * size];
        Vector2[] arrowShape =
        {
            new Vector2(size * 0.50f, size * 0.96f),
            new Vector2(size * 0.91f, size * 0.12f),
            new Vector2(size * 0.50f, size * 0.32f),
            new Vector2(size * 0.09f, size * 0.12f)
        };
        Color arrowColour = new Color(0.06f, 0.94f, 1f, 1f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool inside = IsPointInsidePolygon(
                    new Vector2(x + 0.5f, y + 0.5f),
                    arrowShape);
                pixels[y * size + x] = inside ? arrowColour : Color.clear;
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static bool IsPointInsidePolygon(Vector2 point, Vector2[] polygon)
    {
        bool inside = false;
        for (int current = 0, previous = polygon.Length - 1;
             current < polygon.Length;
             previous = current++)
        {
            Vector2 a = polygon[current];
            Vector2 b = polygon[previous];
            bool crosses = (a.y > point.y) != (b.y > point.y)
                           && point.x < (b.x - a.x)
                           * (point.y - a.y)
                           / Mathf.Max(Mathf.Abs(b.y - a.y), 0.0001f)
                           * Mathf.Sign(b.y - a.y)
                           + a.x;
            if (crosses)
            {
                inside = !inside;
            }
        }
        return inside;
    }

    private static Texture2D CreateGaugeFaceTexture()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Dashboard Gauge Face",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[size * size];
        Vector2 centre = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), centre) / radius;
                Color colour;
                if (distance > 1f)
                {
                    colour = Color.clear;
                }
                else if (distance > 0.94f)
                {
                    colour = new Color(0.38f, 0.45f, 0.48f, 0.98f);
                }
                else if (distance > 0.89f)
                {
                    colour = new Color(0.04f, 0.055f, 0.065f, 0.98f);
                }
                else
                {
                    float centreGlow = Mathf.Clamp01(1f - distance);
                    colour = new Color(
                        0.018f + centreGlow * 0.018f,
                        0.026f + centreGlow * 0.028f,
                        0.032f + centreGlow * 0.035f,
                        0.94f);
                }
                pixels[y * size + x] = colour;
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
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

    private void OnDestroy()
    {
        DestroyGeneratedObject(gaugeFaceTexture);
        DestroyGeneratedObject(finishArrowTexture);
        gaugeFaceTexture = null;
        finishArrowTexture = null;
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
