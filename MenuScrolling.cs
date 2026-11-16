using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;

namespace BigscreenModeratorAlerts
{
    internal sealed class MenuScrolling
    {
        private readonly MelonLogger.Instance logger;
        private readonly List<LayoutElement> addedLayouts = new List<LayoutElement>();
        private RectTransform? panel;
        private RectTransform? content;
        private VerticalLayoutGroup? group;
        private ScrollRect? scroll;
        private RectMask2D? mask;
        private RectTransform? blockedPanel;
        private Vector2 originalPanelSize;
        private Vector2 originalAnchorMin;
        private Vector2 originalAnchorMax;
        private Vector2 originalPivot;
        private Vector2 originalSize;
        private Vector2 originalPosition;
        private bool originalControlHeight;
        private bool originalExpandHeight;
        private int lastCount = -1;
        private float lastHeight = -1f;
        private float lastViewportHeight = -1f;

        public MenuScrolling(MelonLogger.Instance logger) => this.logger = logger;

        public void Refresh(Transform contentTransform, Canvas canvas)
        {
            if (panel == null || content == null || group == null || scroll == null)
            {
                if (!Attach(contentTransform))
                    return;
            }

            float height = group!.padding.top + group.padding.bottom;
            for (int i = 0; i < content!.childCount; i++)
            {
                RectTransform child = content.GetChild(i).GetComponent<RectTransform>();
                if (child == null || !child.gameObject.activeSelf)
                    continue;
                LayoutElement layout = child.GetComponent<LayoutElement>();
                if (layout == null)
                {
                    layout = child.gameObject.AddComponent<LayoutElement>();
                    layout.minHeight = 30f;
                    layout.preferredHeight = 30f;
                    addedLayouts.Add(layout);
                }
                height += Mathf.Max(30f, LayoutUtility.GetPreferredHeight(child));
            }
            int count = 0;
            for (int i = 0; i < content.childCount; i++)
                if (content.GetChild(i).gameObject.activeSelf)
                    count++;
            height += Mathf.Max(0, count - 1) * group.spacing;
            float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            float available = Mathf.Max(1f, Screen.height / scale + panel!.anchoredPosition.y - 10f);
            float viewportHeight = Mathf.Min(height, available);
            bool changed = count != lastCount || !Mathf.Approximately(height, lastHeight) ||
                !Mathf.Approximately(viewportHeight, lastViewportHeight);
            if (!changed && Mathf.Approximately(panel.sizeDelta.y, viewportHeight))
                return;

            float previousPosition = lastCount < 0 ? 1f : scroll!.verticalNormalizedPosition;
            Vector2 size = panel.sizeDelta;
            size.y = viewportHeight;
            panel.sizeDelta = size;
            content.sizeDelta = new Vector2(0f, height);
            Canvas.ForceUpdateCanvases();
            scroll!.verticalNormalizedPosition = Mathf.Clamp01(previousPosition);
            lastCount = count;
            lastHeight = height;
            lastViewportHeight = viewportHeight;
        }

        private bool Attach(Transform contentTransform)
        {
            RectTransform candidateContent = contentTransform.GetComponent<RectTransform>();
            RectTransform candidatePanel = contentTransform.parent.GetComponent<RectTransform>();
            VerticalLayoutGroup candidateGroup = contentTransform.GetComponent<VerticalLayoutGroup>();
            if (candidateContent == null || candidatePanel == null || candidateGroup == null)
            {
                logger.Error("Cannot make Mod Selection scrollable: expected layout is missing.");
                return false;
            }
            if (blockedPanel == candidatePanel)
                return false;
            if (candidatePanel.GetComponent<ScrollRect>() != null ||
                candidatePanel.GetComponent<RectMask2D>() != null)
            {
                logger.Warning("Mod Selection already has scrolling or a mask; leaving its layout unchanged.");
                blockedPanel = candidatePanel;
                return false;
            }

            panel = candidatePanel;
            content = candidateContent;
            group = candidateGroup;
            originalPanelSize = panel.sizeDelta;
            originalAnchorMin = content.anchorMin;
            originalAnchorMax = content.anchorMax;
            originalPivot = content.pivot;
            originalSize = content.sizeDelta;
            originalPosition = content.anchoredPosition;
            originalControlHeight = group.childControlHeight;
            originalExpandHeight = group.childForceExpandHeight;
            lastCount = -1;

            group.childControlHeight = true;
            group.childForceExpandHeight = false;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            mask = panel.gameObject.AddComponent<RectMask2D>();
            scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = panel;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 35f;
            logger.Msg("Mod Selection now supports mouse-wheel and drag scrolling.");
            return true;
        }

        public void Dispose()
        {
            if (scroll != null)
                UnityEngine.Object.Destroy(scroll);
            if (mask != null)
                UnityEngine.Object.Destroy(mask);
            foreach (LayoutElement layout in addedLayouts)
                if (layout != null)
                    UnityEngine.Object.Destroy(layout);
            addedLayouts.Clear();
            if (panel != null)
                panel.sizeDelta = originalPanelSize;
            if (content != null)
            {
                content.anchorMin = originalAnchorMin;
                content.anchorMax = originalAnchorMax;
                content.pivot = originalPivot;
                content.sizeDelta = originalSize;
                content.anchoredPosition = originalPosition;
            }
            if (group != null)
            {
                group.childControlHeight = originalControlHeight;
                group.childForceExpandHeight = originalExpandHeight;
            }
            panel = null;
            content = null;
            group = null;
            scroll = null;
            mask = null;
            blockedPanel = null;
            lastCount = -1;
        }
    }
}
