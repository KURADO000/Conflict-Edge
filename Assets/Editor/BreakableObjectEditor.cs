using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(BreakableObject))]
public sealed class BreakableObjectEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

        Draw("deathAnimation");
        Draw("deathSound");
        EditorGUILayout.Space();
        Draw("useFreeFall");

        if (serializedObject.FindProperty("useFreeFall").boolValue)
        {
            Draw("landedIdleAnimation");
            Draw("landingSound");
            Draw("freeFallGravityScale");
        }
        else
        {
            Draw("result");
            if ((BreakableObject.DeathResult)serializedObject.FindProperty("result").enumValueIndex ==
                BreakableObject.DeathResult.Disappear)
            {
                Draw("duration");
                Draw("motion");
                if ((BreakableObject.MotionType)serializedObject.FindProperty("motion").enumValueIndex !=
                    BreakableObject.MotionType.None)
                {
                    Draw("motionOffset");
                    Draw("useLocalDirection");
                    if ((BreakableObject.MotionType)serializedObject.FindProperty("motion").enumValueIndex ==
                        BreakableObject.MotionType.Arc)
                        Draw("arcHeight");
                }
            }
        }

        EditorGUILayout.Space();
        Draw("alertEnemiesOnBreak");
        if (serializedObject.FindProperty("alertEnemiesOnBreak").boolValue)
            Draw("enemyAlertRadius");
        Draw("replacementBgmEvent");
        Draw("currentBgmEmitter");

        serializedObject.ApplyModifiedProperties();
    }

    private void Draw(string propertyName)
    {
        EditorGUILayout.PropertyField(serializedObject.FindProperty(propertyName));
    }
}
