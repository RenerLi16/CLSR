using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// Visible storage camp. Its reward is public from the start; the tag
/// switches to CLAIMED once an expedition passes the camp's node.
/// The reward itself comes from the scenario data for <see cref="nodeId"/>.
/// </summary>
public class StorageCampMarker : MonoBehaviour
{
    [Tooltip("Scenario node whose logistics reward this camp represents.")]
    [SerializeField]
    private string nodeId;

    public string NodeId => nodeId;

    private int reward;
    private WorldLabel campLabel;
    private RescueGameController gameController;
    private Renderer markerRenderer;
    private Color unclaimedColor;

    private void Awake()
    {
        markerRenderer = GetComponent<Renderer>();

        if (markerRenderer != null)
        {
            unclaimedColor = markerRenderer.material.color;
        }

        Camera activeCamera = Camera.main;
        Vector3 up = activeCamera != null ? activeCamera.transform.up : Vector3.up;
        Vector3 right = activeCamera != null ? activeCamera.transform.right : Vector3.right;
        float labelScale = WorldLabel.SceneScale;

        campLabel = WorldLabel.Create(
            "StorageTag_" + nodeId,
            transform.position + up * (transform.localScale.y * 0.75f + 0.3f * labelScale) +
                right * (0.58f * labelScale),
            new Vector2(300f, 76f),
            new Vector2(1f, 0.5f),
            46,
            TextAnchor.MiddleCenter
        );
        campLabel.transform.SetParent(transform.parent, true);
    }

    private void Start()
    {
        gameController = FindAnyObjectByType<RescueGameController>();

        ScenarioController scenarioController = FindAnyObjectByType<ScenarioController>();
        RescueNodeDefinition definition =
            scenarioController != null ? scenarioController.GetDefinition(nodeId) : null;

        if (definition == null)
        {
            Debug.LogWarning("Storage camp " + name + " points at unknown node " + nodeId + ".");
            return;
        }

        reward = definition.logisticsReward;
    }

    private bool retired;

    /// <summary>
    /// Removes the supply badge and its STORAGE tag for rules without storage rewards (the
    /// four-round and archived six-round runs). The node itself stays a normal searchable site.
    /// </summary>
    public void Retire()
    {
        retired = true;
        if (markerRenderer == null) markerRenderer = GetComponent<Renderer>();
        if (markerRenderer != null) markerRenderer.enabled = false; // also hides the map overlay stand-in
        if (campLabel != null) campLabel.gameObject.SetActive(false);
        enabled = false;
    }

    private void LateUpdate()
    {
        if (campLabel == null || retired)
        {
            return;
        }

        bool claimed = gameController != null && gameController.IsStorageCampClaimed(nodeId);

        campLabel.Content = claimed
            ? Loc.T("camp.1638", "<b>CLAIMED</b>")
            : Loc.T("camp.1639", "<b>STORAGE +{0}</b>", reward);

        if (markerRenderer != null)
        {
            markerRenderer.material.color = claimed
                ? new Color(0.45f, 0.45f, 0.45f, 1f)
                : unclaimedColor;
        }
    }
}
