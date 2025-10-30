using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Onboarding/Tutorial Sequence", fileName = "NewOnboardingSequence")]
public class OnboardingSequence : ScriptableObject
{
    [SerializeField] private List<OnboardingStep> steps = new List<OnboardingStep>();

    public IReadOnlyList<OnboardingStep> Steps => steps;

#if UNITY_EDITOR
    private void OnValidate()
    {
        // Trim whitespace to prevent accidental formatting issues in text blocks.
        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            step.title = step.title?.Trim() ?? string.Empty;
            step.body = step.body?.Trim() ?? string.Empty;
            steps[i] = step;
        }
    }
#endif
}

[Serializable]
public struct OnboardingStep
{
    [Tooltip("Primary heading shown for the onboarding card.")]
    public string title;

    [Tooltip("Detailed guidance text shown underneath the title.")]
    [TextArea(3, 6)] public string body;

    [Tooltip("Optional supporting visual. Leave empty to omit the image slot.")]
    public Sprite illustration;
}
