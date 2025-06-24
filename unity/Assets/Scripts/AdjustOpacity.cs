using UnityEngine;

public class AdjustOpacity : MonoBehaviour
{
    private Renderer objectRenderer;
    private Material materialInstance;

    void Start()
    {
        objectRenderer = GetComponent<Renderer>();
        materialInstance = objectRenderer.material;
    }

    public void SetOpacity(float opacity)
    {
        opacity = Mathf.Clamp01(opacity);

        if (opacity == 0f)
        {
            objectRenderer.enabled = false;
        }
        else
        {
            if (!objectRenderer.enabled)
            {
                objectRenderer.enabled = true;
            }

            Color color = materialInstance.color;
            color.a = opacity;
            materialInstance.color = color;
        }
    }
}
