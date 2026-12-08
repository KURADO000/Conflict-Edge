using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class DestroyVfxAfterAnimation : MonoBehaviour
{
    private IEnumerator Start()
    {
        Animator targetAnimator = GetComponentInChildren<Animator>(true);
        if (targetAnimator == null)
        {
            Debug.LogWarning("DestroyVfxAfterAnimation: Không tìm thấy Animator trong VFX prefab.", this);
            yield break;
        }

        yield return null;

        if (targetAnimator.runtimeAnimatorController == null)
        {
            Debug.LogWarning("DestroyVfxAfterAnimation: Animator của VFX không có Runtime Animator Controller.", this);
            yield break;
        }

        while (targetAnimator != null && targetAnimator.isActiveAndEnabled)
        {
            if (!targetAnimator.IsInTransition(0) &&
                targetAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f)
            {
                Destroy(gameObject);
                yield break;
            }

            yield return null;
        }
    }
}

