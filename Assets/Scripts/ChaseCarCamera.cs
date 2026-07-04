using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class ChaseCarCamera : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 followOffset = new Vector3(0f, 4.25f, -8.6f);
    [SerializeField] private float positionSmoothness = 6.5f;
    [SerializeField] private float rotationSmoothness = 8f;
    [SerializeField] private float lookAheadDistance = 7.5f;
    [SerializeField] private float cameraCollisionRadius = 0.32f;

    private Camera chaseCamera;
    private PhysicsCarController targetCar;

    private void Awake()
    {
        chaseCamera = GetComponent<Camera>();
    }

    private void Start()
    {
        FindTargetIfNeeded();
        SnapToTarget();
    }

    private void LateUpdate()
    {
        FindTargetIfNeeded();
        if (target == null)
        {
            return;
        }

        Vector3 lookPoint = target.position
                            + target.up * 1.25f
                            + target.forward * lookAheadDistance;
        Vector3 desiredPosition = ResolveCameraCollision(
            target.position + target.up * 1.25f,
            target.TransformPoint(followOffset));
        float positionBlend = 1f - Mathf.Exp(-positionSmoothness * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, desiredPosition, positionBlend);

        Quaternion desiredRotation = Quaternion.LookRotation(lookPoint - transform.position, Vector3.up);
        float rotationBlend = 1f - Mathf.Exp(-rotationSmoothness * Time.deltaTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, rotationBlend);

        if (chaseCamera != null && targetCar != null)
        {
            float speedFov = Mathf.Lerp(64f, 76f, Mathf.InverseLerp(0f, 170f, targetCar.SpeedKph));
            chaseCamera.fieldOfView = Mathf.Lerp(
                chaseCamera.fieldOfView,
                speedFov,
                1f - Mathf.Exp(-3.5f * Time.deltaTime));
        }
    }

    private void FindTargetIfNeeded()
    {
        if (target != null)
        {
            if (targetCar == null)
            {
                targetCar = target.GetComponent<PhysicsCarController>();
            }
            return;
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            target = player.transform;
            targetCar = player.GetComponent<PhysicsCarController>();
        }
    }

    private void SnapToTarget()
    {
        if (target == null)
        {
            return;
        }

        transform.position = target.TransformPoint(followOffset);
        Vector3 lookPoint = target.position + target.up * 1.25f + target.forward * lookAheadDistance;
        transform.rotation = Quaternion.LookRotation(lookPoint - transform.position, Vector3.up);
    }

    private Vector3 ResolveCameraCollision(Vector3 origin, Vector3 desiredPosition)
    {
        Vector3 direction = desiredPosition - origin;
        float distance = direction.magnitude;
        if (distance < 0.01f)
        {
            return desiredPosition;
        }

        RaycastHit[] hits = Physics.SphereCastAll(
            origin,
            cameraCollisionRadius,
            direction.normalized,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        float nearestDistance = distance;

        foreach (RaycastHit hit in hits)
        {
            if (target != null && hit.collider.transform.IsChildOf(target))
            {
                continue;
            }

            nearestDistance = Mathf.Min(nearestDistance, hit.distance);
        }

        return origin + direction.normalized * Mathf.Max(0.6f, nearestDistance - 0.2f);
    }
}
