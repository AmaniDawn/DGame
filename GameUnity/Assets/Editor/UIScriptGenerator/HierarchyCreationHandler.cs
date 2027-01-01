using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DGame;
#if TextMeshPro
using TMPro;
#endif
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [InitializeOnLoad]
    internal static class HierarchyCreationHandler
    {
        private const string COMMON = "Assets/BundleAssets/UIRaw/Atlas/Common/";

        static HierarchyCreationHandler()
        {
            ObjectChangeEvents.changesPublished += OnObjectChanges;
        }

#if !UNITY_2022_3_OR_NEWER
        // isProcessing 在 2022.2 的后期补丁中加入，次版本宏不能区分。
        private static readonly Func<bool> s_undoProcessing = typeof(Undo).GetProperty("isProcessing")
            ?.GetMethod?.CreateDelegate(typeof(Func<bool>)) as Func<bool>;
#endif

        private static bool IsProcessingUndo()
        {
#if UNITY_2022_3_OR_NEWER
            return Undo.isProcessing;
#else
            return s_undoProcessing?.Invoke() == true;
#endif
        }

        private static void OnObjectChanges(ref ObjectChangeEventStream changes)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || IsProcessingUndo())
            {
                return;
            }

            // Unity 菜单会同时创建子节点和画布，只处理本次创建且被菜单选中的控件根节点。
            var root = Selection.activeGameObject;
            if (!root || root.transform is not RectTransform || EditorUtility.IsPersistent(root)
                || PrefabUtility.IsPartOfPrefabInstance(root))
            {
                return;
            }

            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy)
                {
                    continue;
                }
                changes.GetCreateGameObjectHierarchyEvent(i, out var created);
#if UNITY_6000_4_OR_NEWER
                if (created.entityId == root.GetEntityId())
#else
                if (created.instanceId == root.GetInstanceID())
#endif
                {
                    ApplyDefaults(root);
                    return;
                }
            }
        }

        private static UIComponentName? GetControlType(GameObject root)
        {
            // 只接受创建菜单的默认名称和 Unity 自动追加的数字，避免误改业务节点。
            string name = Regex.Replace(root.name, @" \(\d+\)$", "");
            return name switch
            {
                "Button" or "Button (Legacy)" or "UIButton" when root.GetComponent<Button>() => UIComponentName.Button,
                "Image" or "UIImage" or "Panel" when root.GetComponent<Image>() => UIComponentName.Image,
                "RawImage" when root.GetComponent<RawImage>() => UIComponentName.RawImage,
                "Text (Legacy)" or "UIText" when root.GetComponent<Text>() => UIComponentName.Text,
                "Scroll View" when root.GetComponent<ScrollRect>() => UIComponentName.ScrollRect,
                "Scrollbar" when root.GetComponent<Scrollbar>() => UIComponentName.Scrollbar,
                "Slider" when root.GetComponent<Slider>() => UIComponentName.Slider,
                "Toggle" when root.GetComponent<Toggle>() => UIComponentName.Toggle,
                "InputField (Legacy)" when root.GetComponent<InputField>() => UIComponentName.InputField,
                "Dropdown (Legacy)" when root.GetComponent<Dropdown>() => UIComponentName.Dropdown,
#if TextMeshPro
                "InputField (TMP)" when root.GetComponent<TMP_InputField>() => UIComponentName.TMP_InputField,
                "Dropdown" when root.GetComponent<TMP_Dropdown>() => UIComponentName.TMP_Dropdown,
                "Text (TMP)" when root.GetComponent<TextMeshProUGUI>() => UIComponentName.TextMeshProUGUI,
#endif
                _ => null
            };
        }

        private static void ApplyDefaults(GameObject root)
        {
            var type = GetControlType(root);
            if (!type.HasValue)
            {
                return;
            }

            Undo.RegisterFullObjectHierarchyUndo(root, "创建 UI 控件");
            var rule = UIScriptGeneratorSettings.GetScriptGenerateRulers()?.Find(r => r.componentName == type.Value);
            if (!string.IsNullOrEmpty(rule?.uiElementRegex))
            {
                root.name = UniqueName(root, rule.uiElementRegex + "Default");
            }

            // 更换脚本会使旧的托管组件失效。先保存引用所在节点，转换后再取回同一节点的组件。
            var rebind = CaptureBindings(root);
            if (root.TryGetComponent<Button>(out var button) && button.GetType() == typeof(Button))
            {
                ClassReplaceHelper.ReplaceClass(button, typeof(UIButton));
            }
            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                bool rootImage = image.gameObject == root && type == UIComponentName.Image;
                bool empty = !image.sprite;
                ApplySprite(image, rootImage || (image.gameObject == root && type == UIComponentName.Button));
                if (rootImage && empty)
                {
                    image.raycastTarget = false;
                }
                if (image.GetType() == typeof(Image))
                {
                    ClassReplaceHelper.ReplaceClass(image, typeof(UIImage));
                }
            }

            foreach (var text in root.GetComponentsInChildren<Text>(true))
            {
                text.raycastTarget = false;
                if (text.GetType() == typeof(Text))
                {
                    ClassReplaceHelper.ReplaceClass(text, typeof(UIText));
                }
            }
#if TextMeshPro
            foreach (var text in root.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.raycastTarget = false;
            }
#endif
            rebind?.Invoke();
        }

        private static Action CaptureBindings(GameObject root)
        {
            Action rebind = null;
            foreach (var selectable in root.GetComponentsInChildren<Selectable>(true))
            {
                var owner = selectable.gameObject;
                selectable.transition = Selectable.Transition.None;
                if (selectable.targetGraphic is Image target)
                {
                    var targetObject = target.gameObject;
                    selectable.targetGraphic = null;
                    rebind += () => owner.GetComponent<Selectable>().targetGraphic = targetObject.GetComponent<Image>();
                }
                switch (selectable)
                {
                    case Toggle toggle when toggle.graphic:
                        var checkmark = toggle.graphic.gameObject;
                        rebind += () => toggle.graphic = checkmark.GetComponent<Graphic>();
                        break;
                    case InputField input:
                        var text = input.textComponent?.gameObject;
                        var placeholder = input.placeholder?.gameObject;
                        input.textComponent = null;
                        input.placeholder = null;
                        rebind += () =>
                        {
                            input.textComponent = text?.GetComponent<Text>();
                            input.placeholder = placeholder?.GetComponent<Graphic>();
                        };
                        break;
                    case Dropdown dropdown:
                        var caption = dropdown.captionText?.gameObject;
                        var item = dropdown.itemText?.gameObject;
                        dropdown.captionText = null;
                        dropdown.itemText = null;
                        rebind += () =>
                        {
                            dropdown.captionText = caption?.GetComponent<Text>();
                            dropdown.itemText = item?.GetComponent<Text>();
                        };
                        break;
                }
            }
            return rebind;
        }

        private static string UniqueName(GameObject root, string stem)
        {
            var binding = root.GetComponentInParent<UIBindComponent>(true);
            var scope = binding ? binding.transform : root.transform.root;
            var used = new HashSet<string>();
            foreach (var child in scope.GetComponentsInChildren<Transform>(true))
            {
                used.Add(child.name);
            }
            string name = stem;
            for (int i = 1; used.Contains(name); i++)
            {
                name = stem + i;
            }
            return name;
        }

        private static void ApplySprite(Image image, bool useDefault)
        {
            var sprite = image.sprite;
            string target;
            if (!sprite)
            {
                if (!useDefault)
                {
                    return;
                }
                target = "DUISprite";
            }
            else
            {
                target = sprite.name switch
                {
                    "UISprite" => "DUISprite",
                    "Background" or "InputFieldBackground" => "DBackground",
                    "UIMask" => "DUIMask",
                    "Checkmark" => "DCheckmark",
                    "Knob" => "DKnob",
                    "DropdownArrow" => "DDropDownArrow",
                    _ => null
                };
                if (target == null || sprite != AssetDatabase.GetBuiltinExtraResource<Sprite>($"UI/Skin/{sprite.name}.psd"))
                {
                    return;
                }
            }

            var replacement = AssetDatabase.LoadAssetAtPath<Sprite>(COMMON + target + ".png");
            if (replacement)
            {
                image.sprite = replacement;
                if (!sprite)
                {
                    image.type = Image.Type.Sliced;
                }
            }
        }
    }
}
