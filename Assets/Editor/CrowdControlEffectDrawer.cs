using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(CrowdControlEffect))]
public sealed class CrowdControlEffectDrawer : PropertyDrawer
{
    private const float Spacing = 2f;

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        EditorGUI.indentLevel++;

        float y = position.y;
        bool hasDrawnField = false;
        SerializedProperty child = property.Copy();
        SerializedProperty end = child.GetEndProperty();

        if (child.NextVisible(true))
        {
            do
            {
                if (SerializedProperty.EqualContents(child, end))
                {
                    break;
                }

                if (ShouldHideGrabField(child, property))
                {
                    continue;
                }

                if (ShouldHideGroundSlideField(child, property))
                {
                    continue;
                }

                if (hasDrawnField)
                {
                    y += Spacing;
                }

                float height = EditorGUI.GetPropertyHeight(child, true);
                EditorGUI.PropertyField(
                    new Rect(position.x, y, position.width, height),
                    child,
                    true);
                y += height;
                hasDrawnField = true;
            }
            while (child.NextVisible(false));
        }

        EditorGUI.indentLevel--;
        EditorGUI.EndProperty();
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = 0f;
        bool hasCountedField = false;
        SerializedProperty child = property.Copy();
        SerializedProperty end = child.GetEndProperty();

        if (child.NextVisible(true))
        {
            do
            {
                if (SerializedProperty.EqualContents(child, end))
                {
                    break;
                }

                if (ShouldHideGrabField(child, property))
                {
                    continue;
                }

                if (ShouldHideGroundSlideField(child, property))
                {
                    continue;
                }

                if (hasCountedField)
                {
                    height += Spacing;
                }

                height += EditorGUI.GetPropertyHeight(child, true);
                hasCountedField = true;
            }
            while (child.NextVisible(false));
        }

        return height;
    }

    private static bool ShouldHideGrabField(SerializedProperty child, SerializedProperty effect)
    {
        if (child.name != nameof(CrowdControlEffect.grabTargetAnimation))
        {
            return false;
        }

        SerializedProperty type = effect.FindPropertyRelative(nameof(CrowdControlEffect.type));
        return type == null || type.enumValueIndex != (int)CrowdControlType.Grab;
    }

    private static bool ShouldHideGroundSlideField(SerializedProperty child, SerializedProperty effect)
    {
        if (effect.name != "landingLaunch")
        {
            return false;
        }

        return child.name == nameof(CrowdControlEffect.groundSlideDistance) ||
               child.name == nameof(CrowdControlEffect.groundSlideDuration) ||
               child.name == nameof(CrowdControlEffect.groundContactWaitTimeout);
    }
}
