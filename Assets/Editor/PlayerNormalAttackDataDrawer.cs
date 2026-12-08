using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(PlayerNormalAttack.AttackData))]
public sealed class PlayerNormalAttackDataDrawer : PropertyDrawer
{
    private const float Spacing = 2f;

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);

        label.text = GetAttackLabel(property.propertyPath);
        Rect foldoutRect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, label, true);

        if (property.isExpanded)
        {
            EditorGUI.indentLevel++;
            float y = foldoutRect.yMax + Spacing;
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

                    float height = EditorGUI.GetPropertyHeight(child, true);
                    Rect childRect = new Rect(position.x, y, position.width, height);
                    EditorGUI.PropertyField(childRect, child, true);
                    y += height + Spacing;
                }
                while (child.NextVisible(false));
            }

            EditorGUI.indentLevel--;
        }

        EditorGUI.EndProperty();
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (!property.isExpanded)
        {
            return height;
        }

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

                height += Spacing + EditorGUI.GetPropertyHeight(child, true);
            }
            while (child.NextVisible(false));
        }

        return height;
    }

    private static string GetAttackLabel(string propertyPath)
    {
        const string arrayElementMarker = ".Array.data[";
        int markerIndex = propertyPath.LastIndexOf(arrayElementMarker);
        if (markerIndex >= 0)
        {
            int indexStart = markerIndex + arrayElementMarker.Length;
            int indexEnd = propertyPath.IndexOf(']', indexStart);
            if (indexEnd > indexStart && int.TryParse(propertyPath.Substring(indexStart, indexEnd - indexStart), out int index))
            {
                return $"Attack {index + 1}";
            }
        }

        return "Attack";
    }
}
