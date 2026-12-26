using System;
using Claw.Core;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.UserInterface.HUD;
using TMPro;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class RemoteNameplateUI
    {
        private static RectTransform? FindFollowerTemplate()
        {
            foreach (var follower in UnityEngine.Object.FindObjectsOfType<GUI_FollowUnit>())
            {
                if (follower == null) continue;
                var rt = follower.GetComponent<RectTransform>();
                if (rt != null) return rt;
            }
            return null;
        }

        public static GameObject? TryCreate(Behaviour_Unit? unit, string label)
        {
            if (unit == null) return null;

            try
            {
                GameObject gui = GameObject.FindWithTag("RunGUI");
                if (gui == null)
                {
                    Debug.Log("[Nameplate] No RunGUI canvas; using fallback");
                    return null;
                }

                Canvas canvas = gui.GetComponentInChildren<Canvas>(true);
                if (canvas == null)
                {
                    Debug.Log("[Nameplate] No Canvas under RunGUI; using fallback");
                    return null;
                }

                if (SingletonBehaviour<RunCamera>.Instance == null)
                {
                    Debug.Log("[Nameplate] No RunCamera; using fallback");
                    return null;
                }

                TMP_FontAsset? font = null;
                Material? fontMaterial = null;
                foreach (var existing in canvas.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    if (existing == null || existing.font == null) continue;
                    font = existing.font;
                    fontMaterial = existing.fontSharedMaterial;
                    break;
                }

                if (font == null)
                {
                    Debug.Log("[Nameplate] No TMP font found in run GUI; using fallback");
                    return null;
                }

                var go = new GameObject($"DMDWithFriends_Nameplate_{label}", typeof(RectTransform));
                go.transform.SetParent(canvas.transform, false);

                var rect = go.GetComponent<RectTransform>();
                rect.sizeDelta = new Vector2(260f, 32f);
                rect.localScale = Vector3.one;

                RectTransform? template = FindFollowerTemplate();
                if (template != null)
                {
                    rect.anchorMin = template.anchorMin;
                    rect.anchorMax = template.anchorMax;
                    rect.pivot = template.pivot;
                    Debug.Log($"[Nameplate] Copied anchors from '{template.name}' " +
                              $"min={rect.anchorMin} max={rect.anchorMax} pivot={rect.pivot}");
                }
                else
                {
                    rect.anchorMin = new Vector2(0.5f, 0.5f);
                    rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    Debug.Log("[Nameplate] No follower template found; assuming centre anchors");
                }

                var text = go.AddComponent<TextMeshProUGUI>();
                text.font = font;
                if (fontMaterial != null) text.fontSharedMaterial = fontMaterial;
                text.text = label;
                text.fontSize = 20f;
                text.alignment = TextAlignmentOptions.Center;
                text.enableWordWrapping = false;
                text.raycastTarget = false;

                var follow = go.AddComponent<GUI_FollowUnit>();
                follow.SetTarget(unit);
                follow.YOffsetPx = 26f;

                go.AddComponent<NameplateDebugProbe>().Init(canvas, rect, label);

                Debug.Log($"[Nameplate] Created TMP nameplate for '{label}' " +
                          $"on canvas '{canvas.name}' (mode={canvas.renderMode})");
                return go;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Nameplate] TMP nameplate failed ({e.Message}); using fallback");
                return null;
            }
        }
    }
}

namespace DMDWithFriends.Net
{
    public class NameplateDebugProbe : MonoBehaviour
    {
        private Canvas _canvas = null!;
        private RectTransform _rect = null!;
        private string _label = null!;
        private int _frames;

        public void Init(Canvas canvas, RectTransform rect, string label)
        {
            _canvas = canvas;
            _rect = rect;
            _label = label;
        }

        private void LateUpdate()
        {
            if (_rect == null) { enabled = false; return; }

            _frames++;
            if (_frames != 5) return;

            var text = GetComponent<TMPro.TextMeshProUGUI>();
            Debug.Log($"[Nameplate] '{_label}' anchoredPos={_rect.anchoredPosition} " +
                      $"worldPos={_rect.position} scale={_rect.lossyScale} " +
                      $"active={gameObject.activeInHierarchy} " +
                      $"canvasScale={(_canvas != null ? _canvas.scaleFactor : -1f)} " +
                      $"text='{(text != null ? text.text : "<none>")}' " +
                      $"color={(text != null ? text.color.ToString() : "-")} " +
                      $"fontSize={(text != null ? text.fontSize : -1f)}");

            enabled = false;
        }
    }
}
