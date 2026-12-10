using System.Collections;
using UnityEngine;

/// <summary>
/// Endless-mode sky change: a wall of the next sky's clouds rises up the screen,
/// the background is swapped while the screen is covered, and the clouds carry
/// on up and away. It sits behind the player and swords, so play never stops.
/// </summary>
public class CloudWipe : MonoBehaviour
{
    const int SortingOrder = -50;

    /// <param name="sprite">Tall cloud-wall image: clouds / solid middle / upside-down clouds (each a third).</param>
    /// <param name="onCovered">Called once, at the moment the screen is fully covered.</param>
    public static CloudWipe Play(Sprite sprite, Rect view, float duration, System.Action onCovered)
    {
        var go = new GameObject("Cloud Wipe");
        var wipe = go.AddComponent<CloudWipe>();
        wipe.StartCoroutine(wipe.Run(sprite, view, duration, onCovered));
        return wipe;
    }

    IEnumerator Run(Sprite sprite, Rect view, float duration, System.Action onCovered)
    {
        Vector2 size = sprite.bounds.size;               // unscaled; a third of it is one screen tall
        float scale = view.height / (size.y / 3f);
        transform.localScale = new Vector3(scale, scale, 1f);
        float tileWidth = size.x;                         // in local units
        float height = size.y * scale;                    // world units (3 screens)

        // Enough copies side by side to cover any screen width while drifting.
        var row = new GameObject("Row").transform;
        row.SetParent(transform, false);
        int copies = Mathf.CeilToInt(view.width / (tileWidth * scale)) + 3;
        for (int c = 0; c < copies; c++)
        {
            var sr = new GameObject("Tile").AddComponent<SpriteRenderer>();
            sr.transform.SetParent(row, false);
            sr.transform.localPosition = new Vector3((c - 1) * tileWidth, 0f, 0f);
            sr.sprite = sprite;
            sr.sortingOrder = SortingOrder;
        }

        // Start just below the screen, finish just above it.
        float startY = view.yMin - height * 0.5f;
        float endY = view.yMax + height * 0.5f;
        bool covered = false;
        float drift = 0f;

        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            // Smooth in and out, lingering a little while the screen is covered.
            float eased = k < 0.5f ? 0.5f * Mathf.Pow(2f * k, 0.8f) : 1f - 0.5f * Mathf.Pow(2f - 2f * k, 0.8f);
            transform.position = new Vector3(view.center.x, Mathf.Lerp(startY, endY, eased), 5f);

            drift = Mathf.Repeat(drift + Time.deltaTime * 2f / scale, tileWidth);
            row.localPosition = new Vector3(-drift, 0f, 0f);

            if (!covered && k >= 0.5f)
            {
                covered = true;
                onCovered?.Invoke();
            }
            yield return null;
        }
        if (!covered) onCovered?.Invoke();
        Destroy(gameObject);
    }
}
