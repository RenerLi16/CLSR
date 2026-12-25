using UnityEngine;

/// <summary>
/// A survivor figure placed at a Cedar Valley site for the telescope sighting. Figures are
/// authored inactive (Tools > Cedar Valley > Telescope > Build Lookout And Sites) and only the
/// observed site's figures are switched on, for the length of one sighting, so the planning map
/// never shows them. Animation is procedural: walking figures follow a closed path through the
/// site clearing with feet planted on the ground, standing and seated figures shift, breathe and
/// look around. Every sighting starts from the same pose. Presentation only: nothing here reads or
/// changes game state.
/// </summary>
public sealed class SurvivorFigure : MonoBehaviour
{
    public enum Pose { Standing, Walking, Seated }

    public Pose pose = Pose.Standing;
    public Transform pelvis, torso, head, armL, armR, foreL, foreR, legL, legR, shinL, shinR;
    [Tooltip("Walking: closed path in world space, ground height included.")]
    public Vector3[] path = new Vector3[0];
    [Tooltip("Walking: ground under the left and the right foot beside each path point.")]
    public Vector3[] pathLeft = new Vector3[0], pathRight = new Vector3[0];
    [Tooltip("Metres per second along the path.")]
    public float walkSpeed = 0.70f;
    [Tooltip("Desynchronises idle motion between figures.")]
    public float phase;
    [Tooltip("Hip to knee, and knee to sole (m).")]
    public float thighLength = 0.40f, shinLength = 0.44f;

    /// <summary>Ground covered by one full cycle of two steps (m).</summary>
    public const float Stride = 1.0f;
    /// <summary>Share of the cycle in which a foot stands on the ground.</summary>
    public const float Stance = 0.6f;
    private const float CornerReach = 0.25f;

    private float pathLength, travelled, clock;
    private Vector3 pelvisRest;
    private Quaternion torsoRest, headRest, armLRest, armRRest, foreLRest, foreRRest, legLRest, legRRest;
    private bool cached;

    private static Quaternion Rest(Transform t) => t != null ? t.localRotation : Quaternion.identity;

    private void Cache()
    {
        if (cached) return;
        cached = true;
        if (pelvis != null) pelvisRest = pelvis.localPosition;
        torsoRest = Rest(torso);
        headRest = Rest(head);
        armLRest = Rest(armL);
        armRRest = Rest(armR);
        foreLRest = Rest(foreL);
        foreRRest = Rest(foreR);
        legLRest = Rest(legL);
        legRRest = Rest(legR);
        pathLength = 0f;
        for (int i = 0; i < path.Length; i++) pathLength += Vector3.Distance(path[i], path[(i + 1) % path.Length]);
    }

    private void OnEnable() => ShowAt(0f);

    private void Update() => ShowAt(clock + Time.deltaTime);

    /// <summary>Poses the figure as it is <paramref name="seconds"/> after a sighting switched it on.</summary>
    public void ShowAt(float seconds)
    {
        Cache();
        clock = seconds;
        float t = seconds + phase * 7.3f;
        switch (pose)
        {
            case Pose.Walking: Walk(seconds); break;
            case Pose.Standing: Stand(t); break;
            case Pose.Seated: Sit(t); break;
        }
    }

    /// <summary>Point on the closed path at a distance along it, with its corners rounded.</summary>
    public Vector3 PathPoint(float distance) => (RawPoint(distance - CornerReach) + 2f * RawPoint(distance) + RawPoint(distance + CornerReach)) * 0.25f;

    private Vector3 RawPoint(float distance)
    {
        float d = Mathf.Repeat(distance, pathLength);
        for (int i = 0; i < path.Length; i++)
        {
            Vector3 a = path[i], b = path[(i + 1) % path.Length];
            float seg = Vector3.Distance(a, b);
            if (d <= seg) return Vector3.Lerp(a, b, seg > 0f ? d / seg : 0f);
            d -= seg;
        }
        return path[0];
    }

    /// <summary>World position of a walker some seconds into a sighting (used by the framing checks).</summary>
    public Vector3 WalkPosition(float seconds)
    {
        Cache();
        return pathLength > 0f ? PathPoint(pathLength * Mathf.Repeat(phase, 1f) + walkSpeed * seconds) : transform.position;
    }

    private void Walk(float seconds)
    {
        if (path.Length < 2 || pathLength <= 0f) return;
        travelled = pathLength * Mathf.Repeat(phase, 1f) + walkSpeed * seconds;
        transform.position = PathPoint(travelled);
        Vector3 heading = PathPoint(travelled + 0.5f) - PathPoint(travelled - 0.5f);
        heading.y = 0f;
        if (heading.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(heading);

        float cycle = Mathf.Repeat(travelled / Stride, 1f);
        float hip = pelvisRest.y - 0.055f + 0.016f * Mathf.Cos(4f * Mathf.PI * (cycle - 0.3f));
        Vector3 left = Foot(legL, cycle), right = Foot(legR, Mathf.Repeat(cycle + 0.5f, 1f));
        // on uneven ground the hips come down far enough for both legs to reach their footprints
        hip = Mathf.Min(hip, Mathf.Min(Reach(legL, left), Reach(legR, right)));
        if (pelvis != null) pelvis.localPosition = new Vector3(pelvisRest.x, hip, pelvisRest.z);
        Place(legL, shinL, left);
        Place(legR, shinR, right);
        // arms swing a little against the legs, from the shoulder, with soft elbows
        float swing = Mathf.Cos(2f * Mathf.PI * (cycle + 0.02f));
        Pitch(armL, armLRest, swing * 13f);
        Pitch(armR, armRRest, -swing * 13f);
        Pitch(foreL, foreLRest, -16f + Mathf.Min(0f, swing) * 8f);
        Pitch(foreR, foreRRest, -16f + Mathf.Min(0f, -swing) * 8f);
        if (torso != null) torso.localRotation = torsoRest * Quaternion.Euler(4f, swing * 2.5f, 0f);
        if (head != null) head.localRotation = headRest * Quaternion.Euler(1f, Mathf.Sin(travelled * 0.7f) * 12f, 0f);
    }

    /// <summary>
    /// Where one foot is now. Footprints lie beside the path one stride apart, on the ground. While a foot
    /// stands it stays on its footprint, on straights, corners and slopes alike; then it lifts to the next one.
    /// </summary>
    private Vector3 Foot(Transform thigh, float cycle)
    {
        bool left = thigh.localPosition.x < 0f;
        float middle = travelled - (cycle - Stance * 0.5f) * Stride;
        Vector3 foot = Footprint(middle, left);
        float lift;
        if (cycle < Stance) lift = 0.045f * Mathf.SmoothStep(0f, 1f, (cycle / Stance - 0.75f) / 0.25f); // the heel comes up before the toe leaves
        else
        {
            float u = (cycle - Stance) / (1f - Stance);
            foot = Footprint(middle + Stride * Mathf.SmoothStep(0f, 1f, u), left); // over the ground between the two prints, not through it
            lift = 0.045f * (1f - u) + 0.065f * Mathf.Sin(Mathf.PI * u);
        }
        foot.y += lift;
        return foot;
    }

    /// <summary>Highest hip (m above the figure's root) from which a leg still reaches its foot.</summary>
    private float Reach(Transform thigh, Vector3 foot)
    {
        Vector3 v = transform.InverseTransformPoint(foot) - new Vector3(thigh.localPosition.x, 0f, 0f);
        float leg = thighLength + shinLength - 0.008f, across = v.x * v.x + v.z * v.z;
        return v.y + Mathf.Sqrt(Mathf.Max(0.3f, leg * leg - across));
    }

    private void Place(Transform thigh, Transform shin, Vector3 foot)
    {
        Vector3 v = thigh.parent.InverseTransformPoint(foot) - thigh.localPosition;
        Bend(new Vector2(v.x, v.y).magnitude, v.z, 0f, thighLength, shinLength, 1f, out float upper, out float lower);
        thigh.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(v.x, -v.y) * Mathf.Rad2Deg) * Quaternion.Euler(upper, 0f, 0f);
        shin.localRotation = Quaternion.Euler(lower, 0f, 0f);
    }

    /// <summary>The ground beside the path at a distance along it.</summary>
    private Vector3 Footprint(float distance, bool left)
    {
        Vector3[] beside = left ? pathLeft : pathRight;
        float d = Mathf.Repeat(distance, pathLength);
        for (int i = 0; i < path.Length; i++)
        {
            float seg = Vector3.Distance(path[i], path[(i + 1) % path.Length]);
            if (d <= seg) return Vector3.Lerp(beside[i], beside[(i + 1) % path.Length], seg > 0f ? d / seg : 0f);
            d -= seg;
        }
        return beside[0];
    }

    /// <summary>
    /// Two-part limb in its own forward plane: pitch angles (degrees) that take the end to a point
    /// <paramref name="forward"/> metres ahead and <paramref name="up"/> above the ground, from a joint at
    /// <paramref name="height"/>. Knees fold forward (side 1), elbows back (side -1).
    /// </summary>
    public static void Bend(float height, float forward, float up, float first, float second, float side, out float upper, out float lower)
    {
        float down = height - up;
        float reach = Mathf.Clamp(Mathf.Sqrt(forward * forward + down * down), Mathf.Abs(first - second) + 0.01f, first + second - 0.004f);
        float line = Mathf.Atan2(forward, down);
        float open = Mathf.Acos(Mathf.Clamp((first * first + reach * reach - second * second) / (2f * first * reach), -1f, 1f));
        float joint = Mathf.PI - Mathf.Acos(Mathf.Clamp((first * first + second * second - reach * reach) / (2f * first * second), -1f, 1f));
        upper = -(line + side * open) * Mathf.Rad2Deg;
        lower = side * joint * Mathf.Rad2Deg;
    }

    private void Stand(float t)
    {
        float shift = Mathf.Sin(t * 0.55f);
        if (torso != null) torso.localRotation = torsoRest * Quaternion.Euler(Mathf.Sin(t * 1.6f) * 1.1f, 0f, shift * 1.8f);
        if (head != null) head.localRotation = headRest * Quaternion.Euler(Mathf.Sin(t * 0.4f) * 5f, Mathf.Sin(t * 0.26f) * 28f, 0f);
        // now and then warms the hands: a slow, small movement
        float warm = Mathf.Max(0f, Mathf.Sin(t * 0.6f));
        Pitch(armL, armLRest, -warm * 8f);
        Pitch(armR, armRRest, -warm * 8f);
        Pitch(foreL, foreLRest, -warm * 10f);
        Pitch(foreR, foreRRest, -warm * 10f);
    }

    private void Sit(float t)
    {
        if (torso != null) torso.localRotation = torsoRest * Quaternion.Euler(Mathf.Sin(t * 1.5f) * 1.3f, 0f, 0f);
        if (head != null) head.localRotation = headRest * Quaternion.Euler(Mathf.Sin(t * 0.35f) * 5f, Mathf.Sin(t * 0.22f) * 24f, 0f);
        Pitch(armL, armLRest, Mathf.Sin(t * 0.6f) * 2f);
        Pitch(armR, armRRest, -Mathf.Sin(t * 0.6f) * 2f);
    }

    private static void Pitch(Transform limb, Quaternion rest, float degrees)
    {
        if (limb != null) limb.localRotation = rest * Quaternion.Euler(degrees, 0f, 0f);
    }
}
