using UnityEngine;
using UnityEngine.SceneManagement;

public enum ExitDirection { Up, Down }

/// <summary>
/// Remembers which floor the player is on. It is static, so it survives scene reloads.
/// </summary>
public static class FloorState
{
    /// <summary>0 = first floor. Down = +1, Up = -1.</summary>
    public static int Depth;
    /// <summary>How the player arrived on this floor (null on the very first floor).</summary>
    public static ExitDirection? ArrivedVia;

    public static event System.Action<int> OnFloorChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() { Depth = 0; ArrivedVia = null; OnFloorChanged = null; }

    public static void Travel(ExitDirection direction)
    {
        Depth += direction == ExitDirection.Down ? 1 : -1;
        ArrivedVia = direction;
        if (OnFloorChanged != null) OnFloorChanged(Depth);
    }
}

/// <summary>
/// Stairs / hatch / ladder. DungeonManager adds this automatically to exit prefabs
/// and sets the direction. The prefab needs a Collider2D set as Trigger.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class StairExit : MonoBehaviour
{
    public ExitDirection direction = ExitDirection.Down;
    public KeyCode interactKey = KeyCode.F;

    [Header("Going UP from the first floor (Depth 0)")]
    [Tooltip("Scene to load (must be in Build Settings). Leave empty to block going up from the first floor.")]
    public string surfaceSceneName = "";

    [Tooltip("Optional 'Press F' hint shown while the player stands on the stairs")]
    public GameObject promptObject;

    bool playerOn;

    private void Reset()
    {
        GetComponent<Collider2D>().isTrigger = true;
    }

    private void Start()
    {
        if (promptObject != null) promptObject.SetActive(false);
    }

    private void Update()
    {
        // Input is read in Update (not in the physics callback) so a key press is never missed
        if (playerOn && Input.GetKeyDown(interactKey))
            Use();
    }

    public void Use()
    {
        if (direction == ExitDirection.Up && FloorState.Depth <= 0)
        {
            if (string.IsNullOrEmpty(surfaceSceneName))
            {
                Debug.Log("Can't go up from the first floor.");
                return;
            }
            FloorState.Depth = 0;
            FloorState.ArrivedVia = null;
            SceneManager.LoadScene(surfaceSceneName);
            return;
        }

        FloorState.Travel(direction);
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); // DungeonManager builds the next floor
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!other.CompareTag("Player")) return;
        playerOn = true;
        if (promptObject != null) promptObject.SetActive(true);
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (!other.CompareTag("Player")) return;
        playerOn = false;
        if (promptObject != null) promptObject.SetActive(false);
    }
}
