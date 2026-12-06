using UnityEngine;

/// <summary>
/// Put this on the secretDoorPrefab (it should look like a wall, with a Collider2D).
/// The player reveals it by standing against it and pressing the interact key.
/// Other systems (bombs, keys, quests...) can call Reveal() directly.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class SecretDoor : MonoBehaviour
{
    public KeyCode interactKey = KeyCode.F;
    [Tooltip("Dust / sound / particles played when the wall opens")]
    public GameObject openEffectPrefab;

    bool playerNear;

    private void Update()
    {
        // Input is read in Update (not in physics callbacks) so the key press is never missed
        if (playerNear && Input.GetKeyDown(interactKey))
            Reveal();
    }

    public void Reveal()
    {
        if (openEffectPrefab != null)
            Instantiate(openEffectPrefab, transform.position, Quaternion.identity);
        Destroy(gameObject);
    }

    private void OnCollisionEnter2D(Collision2D other) { if (other.gameObject.CompareTag("Player")) playerNear = true; }
    private void OnCollisionExit2D(Collision2D other) { if (other.gameObject.CompareTag("Player")) playerNear = false; }
    private void OnTriggerEnter2D(Collider2D other) { if (other.CompareTag("Player")) playerNear = true; }
    private void OnTriggerExit2D(Collider2D other) { if (other.CompareTag("Player")) playerNear = false; }
}