using UnityEngine;

public class CharacterAppearance : MonoBehaviour
{
    public RuntimeAnimatorController moruController;
    public AnimatorOverrideController hachiController;
    private Animator animator;

    // 0은 모루, 1은 하치와레
    public int Selected => animator != null && animator.runtimeAnimatorController == hachiController ? 1 : 0;

    void Awake()
    {
        animator = GetComponent<Animator>();
    }

    public void Select(int character)
    {
        if (character < 0 || character > 1) return;
        if (animator == null) animator = GetComponent<Animator>();
        RuntimeAnimatorController next = character == 1 ? hachiController : moruController;
        if (next == null || animator.runtimeAnimatorController == next) return;

        // 동작은 유지하고, 사용하는 그림만 교체
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        animator.runtimeAnimatorController = next;
        if (state.fullPathHash != 0)
            animator.Play(state.fullPathHash, 0, state.normalizedTime % 1f);
        animator.Update(0f);
    }
}
