#if UNITY_EDITOR

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public class UnityEditorUtil
    {
        // 菜单的目标父级在创建前确定，避免 ObjectFactory 或其他编辑器回调改变 Selection。
        public static void ResetInCanvasFor(RectTransform rectTransform, GameObject parent)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
            {
                if (!parent || !stage.IsPartOfPrefabContents(parent))
                {
                    parent = stage.prefabContentsRoot;
                }
            }
            else
            {
                if (!parent || !parent.scene.IsValid() ||
                    (parent.transform is not RectTransform && !parent.GetComponentInParent<Canvas>(true)))
                {
                    parent = GetOrCreateCanvas().gameObject;
                }

                if (!DGame.Utility.UnityUtil.FindObjectOfType<UnityEngine.EventSystems.EventSystem>())
                {
                    ObjectFactory.CreateGameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
                        typeof(UnityEngine.EventSystems.StandaloneInputModule));
                }
            }

            Undo.SetTransformParent(rectTransform, parent.transform, false, "创建 UI 控件");
            rectTransform.localScale = Vector3.one;
            rectTransform.localRotation = Quaternion.identity;
            rectTransform.localPosition = Vector3.zero;
            Selection.activeGameObject = rectTransform.gameObject;
        }

        /// <summary>
        /// 获取或创建一个带有 Canvas 组件的物体
        /// </summary>
        /// <returns></returns>
        public static Transform GetOrCreateCanvas()
        {
            Canvas canvas = DGame.Utility.UnityUtil.FindObjectOfType<Canvas>();

            if (canvas != null)
            {
                return canvas.transform;
            }
            else
            {
                Canvas canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
                canvasObject.renderMode = RenderMode.ScreenSpaceOverlay;

                GameObject uiRoot = GameObject.Find("UICanvas");

                if (uiRoot != null)
                {
                    canvasObject.transform.SetParent(uiRoot.transform, false);
                }
                return canvasObject.transform;
            }
        }

        public static Rect GetGUIRect(float width, float height)
        {
            return GUILayoutUtility.GetRect(width, height, GUILayout.ExpandWidth(width <= 0), GUILayout.ExpandHeight(height <= 0));
        }

        /// <summary>
        /// 创建一个折叠框布局
        /// </summary>
        /// <param name="action">绘制事件</param>
        /// <param name="label">折叠框标题</param>
        /// <param name="isOpen">是否折叠</param>
        /// <param name="isBox">是否有装饰框</param>
        public static void LayoutFrameBox(System.Action action, string label, ref bool isOpen, bool isBox = false)
        {
            bool open = isOpen;
            LayoutVertical(() =>
            {
                open = GUILayout.Toggle(open, label, GUI.skin.GetStyle("foldout"), GUILayout.ExpandWidth(true), GUILayout.Height(18));

                if (open)
                {
                    action?.Invoke();
                }
            }, isBox);
            isOpen = open;
        }

        /// <summary>
        /// 创建水平布局区域
        /// </summary>
        /// <param name="action"></param>
        /// <param name="isBox"></param>
        public static void LayoutHorizontal(System.Action action, bool isBox = false)
        {
            if (isBox)
            {
                GUIStyle style = new GUIStyle("HelpBox");
                GUILayout.BeginHorizontal(style);
            }
            else
            {
                GUILayout.BeginHorizontal();
            }
            action();
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 创建水平布局区域
        /// </summary>
        /// <param name="action"></param>
        /// <param name="isBox"></param>
        public static void LayoutVertical(System.Action action, bool isBox = false)
        {
            if (isBox)
            {
                GUIStyle style = new GUIStyle("HelpBox")
                {
                    padding = new RectOffset(2, 2, 2, 2)
                };
                GUILayout.BeginVertical(style);
            }
            else
            {
                GUILayout.BeginVertical();
            }
            action();
            GUILayout.EndVertical();
        }

        public static bool DrawAutoSizeButton(string text, float minWidth = 80f, float maxWidth = 400f)
        {
            // 创建根据文本内容调整的GUIStyle
            GUIStyle buttonStyle = new GUIStyle(GUI.skin.button);

            // 计算文本所需的大小
            GUIContent content = new GUIContent(text);
            Vector2 textSize = buttonStyle.CalcSize(content);

            // 设置宽度，限制在最小和最大值之间
            float buttonWidth = Mathf.Clamp(textSize.x + 20f, minWidth, maxWidth);

            // 绘制按钮
            return GUILayout.Button(text, buttonStyle, GUILayout.Width(buttonWidth));
        }
    }
}

#endif
