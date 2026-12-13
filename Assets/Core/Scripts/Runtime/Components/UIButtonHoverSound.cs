using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Blocks.Gameplay.Core
{
    /// <summary>Phát âm Hover khi rê chuột vào một uGUI Button đang bấm được. Gắn tự động bởi UISoundManager.BindUGuiButtons.</summary>
    [DisallowMultipleComponent]
    public class UIButtonHoverSound : MonoBehaviour, IPointerEnterHandler
    {
        private Selectable m_Selectable;

        private void Awake() => m_Selectable = GetComponent<Selectable>();

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (m_Selectable != null && !m_Selectable.IsInteractable()) return;
            UISoundManager.PlayHoverThrottled();
        }
    }
}
