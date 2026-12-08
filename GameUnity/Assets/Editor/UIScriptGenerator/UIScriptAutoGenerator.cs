using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameLogic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

#if TextMeshPro
using TMPro;
#endif

namespace DGame
{
    public partial class UIScriptGenerator
    {
        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent", priority = 84)]
        public static void UIPropertyBindComponent()
        {
            GenerateCSharpScript(false);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent", true)]
        public static bool ValidateUIPropertyBindComponent()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent - UniTask", priority = 85)]
        public static void UIPropertyBindComponentUniTask()
        {
            GenerateCSharpScript(false, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyBindComponent - UniTask", true)]
        public static bool ValidateUIPropertyBindComponentUniTask()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponent", priority = 86)]
        public static void UIPropertyAndListenerBindComponent()
        {
            GenerateCSharpScript(true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponent", true)]
        public static bool ValidateUIPropertyAndListenerBindComponent()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponentUniTask - UniTask", priority = 87)]
        public static void UIPropertyAndListenerBindComponentUniTask()
        {
            GenerateCSharpScript(true, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListenerBindComponentUniTask - UniTask", true)]
        public static bool ValidateUIPropertyAndListenerBindComponentUniTask()
        {
            return UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        #region GenerateGenCSharp

        private static string GetUITypeName(string uiGenTypeName, string fileName, string itemName = null, string dataTypeName = null)
        {
            var uiGenType = UIScriptGeneratorSettings.GetUIGenType(uiGenTypeName);

            if (uiGenType == null)
            {
                return "UIWindow";
            }

            if (uiGenType.bothGeneric)
            {
                return $"{uiGenType.uiTypeName}<{itemName}, {dataTypeName}>";
            }
            return !uiGenType.isGeneric ? uiGenType.uiTypeName : $"{uiGenType.uiTypeName}<{fileName}>";
        }

        public static bool GenerateCSharpScript(bool includeListener, bool isUniTask = false,
            bool isAutoGenerate = false, string savePath = null, string className = null,
            string uiGenTypeName = null, bool isGenImp = false,
            string impSavePath = null, string widgetTypeName = null, string dataTypeName = null)
        {
            var root = Selection.activeTransform;
            if (root == null)
            {
                return false;
            }
            var context = new GenerationContext(isUniTask);
            if (context.Rules == null)
            {
                Debug.LogError(MissingRulesError, null);
                return false;
            }
            var widgetPrefix = context.Rules.WidgetPrefix;
            string fileName = $"{root.name}.cs";
            if (!string.IsNullOrEmpty(className))
            {
                fileName = $"{className}.cs";
            }
            string uiTypeName = GetUITypeName(uiGenTypeName, className, widgetTypeName, dataTypeName);
            if (!isAutoGenerate)
            {
                uiTypeName = "UIWindow";
                if (root.name.StartsWith(widgetPrefix))
                {
                    uiTypeName = "UIWidget";
                    fileName = $"{root.name.Replace(widgetPrefix, string.Empty)}.cs";
                }
            }

            var generatedClassName = fileName.Substring(0, fileName.Length - ".cs".Length);
            if (!GenerationRules.IsValidIdentifier(generatedClassName))
            {
                Debug.LogError($"类名 \"{generatedClassName}\" 不是合法的 C# 标识符", Selection.activeTransform);
                return false;
            }
            if (isAutoGenerate && (string.IsNullOrEmpty(savePath) || (isGenImp && string.IsNullOrEmpty(impSavePath))))
            {
                Debug.LogError("脚本生成目录为空，无法生成");
                return false;
            }

            context.Variables.AppendLine($"\t\tprivate UIBindComponent m_bindComponent;");

            context.Bindings.AppendLine($"\t\t\tm_bindComponent = gameObject.GetComponent<UIBindComponent>();");
            AutoErgodic(root, context);
            if (context.Rules.Failed)
            {
                return false;
            }

            string impScript = null;
            if (isAutoGenerate && isGenImp && !GenerateImpCSharpScript(root, isUniTask, generatedClassName, out impScript))
            {
                return false;
            }
            StringBuilder strFile = new StringBuilder();

            if (includeListener)
            {
                strFile.AppendLine("//----------------------------------------------------------");
                strFile.AppendLine("// <auto-generated>");
                strFile.AppendLine("// -This code was generated.");
                strFile.AppendLine("// -Changes to this file may cause incorrect behavior.");
                strFile.AppendLine("// -will be lost if the code is regenerated.");
                strFile.AppendLine("// <auto-generated/>");
                strFile.AppendLine("//----------------------------------------------------------");
#if TextMeshPro
                strFile.AppendLine("using TMPro;");
#endif
                if (isUniTask)
                {
                    strFile.AppendLine("using Cysharp.Threading.Tasks;");
                }

                strFile.AppendLine("using UnityEngine;");
                strFile.AppendLine("using UnityEngine.UI;");
                // strFile.AppendLine("using DGame;");
                strFile.AppendLine();
                strFile.AppendLine($"namespace {context.Rules.NameSpace}");
                strFile.AppendLine("{");
                strFile.AppendLine($"\tpublic partial class {generatedClassName} : {uiTypeName}");
                strFile.AppendLine("\t{");
            }

            // 脚本工具生成的代码
            strFile.AppendLine($"\t\t#region 脚本工具生成的代码");
            strFile.AppendLine();
            strFile.AppendLine(context.Variables.ToString());
            strFile.AppendLine("\t\tprotected override void ScriptGenerator()");
            strFile.AppendLine("\t\t{");
            {
                strFile.Append(context.Bindings.ToString());
                strFile.Append(context.Listeners.ToString());
            }
            strFile.AppendLine("\t\t}");
            strFile.AppendLine();
            strFile.Append($"\t\t#endregion");
            strFile.AppendLine();

            if (includeListener)
            {
                strFile.AppendLine();
                strFile.AppendLine("\t\t#region 事件");
                strFile.AppendLine();
                strFile.Append(context.Callbacks.ToString());
                strFile.AppendLine($"\t\t#endregion");
                strFile.AppendLine("\t}");
                strFile.AppendLine("}");
            }

            m_textEditor.Delete();
            m_textEditor.text = strFile.ToString();
            m_textEditor.SelectAll();
            m_textEditor.Copy();

            if (isAutoGenerate)
            {
                string path = savePath.Replace("\\", "/");
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                }
                var saveFileName = fileName.Replace(".cs", "_Gen.g.cs");
                var filePath = Path.Combine(path, saveFileName).Replace("\\", "/");

                if (File.Exists(filePath))
                {
                    FileAttributes attributes = File.GetAttributes(filePath);
                    if ((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                    {
                        File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
                    }
                    File.Delete(filePath);
                    AssetDatabase.Refresh();
                }

                File.WriteAllText(filePath, strFile.ToString(), Encoding.UTF8);
                File.SetAttributes(filePath, File.GetAttributes(filePath) | FileAttributes.ReadOnly);
                if (isGenImp)
                {
                    WriteImpCSharpScript(fileName, impSavePath, impScript);
                }
                AssetDatabase.Refresh();
            }
            else
            {
                Debug.Log($"<color=#1E90FF>脚本已生成到剪贴板，请自行Ctl+V粘贴</color>");
            }

            return true;
        }

        private static void AutoErgodic(Transform transform, GenerationContext context)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteAutoScript(child, context);
                // 跳过 "m_item"
                if (child.name.StartsWith(context.Rules.WidgetPrefix))
                {
                    continue;
                }

                AutoErgodic(child, context);
            }
        }

        private static void WriteAutoScript(Transform child, GenerationContext context)
        {
            if (!context.Rules.TryResolveField(child, out var rule, out var componentName, out var varName))
            {
                return;
            }

            if (rule.componentName == UIComponentName.GameObject || rule.isUIWidget)
            {
                if (child.GetComponent<RectTransform>() == null)
                {
                    context.Rules.Fail($"{child.name} 上未找到 RectTransform", child);
                    return;
                }
            }
            else
            {
                if (!TryResolveComponentType(rule.componentName, componentName, out var componentType))
                {
                    context.Rules.Fail($"未找到对应的组件类型: {componentName}", child);
                    return;
                }
                if (child.GetComponent(componentType) == null)
                {
                    context.Rules.Fail($"{child.name} 上未找到组件: {componentType.FullName}", child);
                    return;
                }
            }

            context.Variables.AppendLine($"\t\tprivate {componentName} {varName};");

            if (rule.componentName == UIComponentName.GameObject)
            {
                context.Bindings.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<RectTransform>({context.BindIndex}).gameObject;");
            }
            else if (rule.componentName != UIComponentName.GameObject && rule.isUIWidget)
            {
                context.Bindings.AppendLine($"\t\t\t{varName} = CreateWidget<{componentName}>(m_bindComponent.GetComponent<RectTransform>({context.BindIndex}).gameObject);");
            }
            else
            {
                context.Bindings.AppendLine($"\t\t\t{varName} = m_bindComponent.GetComponent<{componentName}>({context.BindIndex});");
            }
            context.BindIndex++;

            WriteEvent(context.Rules, rule.componentName, varName, context.IsUniTask, EventOutput.PartialDeclaration,
                context.Callbacks, context.Listeners);
        }

        #endregion

        #region GenerateImpCSharp

        private static bool GenerateImpCSharpScript(Transform root, bool isUniTask, string className, out string script)
        {
            script = null;
            var rules = GenerationRules.Capture();
            if (rules == null)
            {
                Debug.LogError(MissingRulesError, null);
                return false;
            }
            StringBuilder strCallback = new StringBuilder();

            AutoImpErgodic(root, rules, strCallback, isUniTask);
            if (rules.Failed)
            {
                return false;
            }
            StringBuilder strFile = new StringBuilder();

#if TextMeshPro
                strFile.AppendLine("using TMPro;");
#endif
            if (isUniTask)
            {
                strFile.AppendLine("using Cysharp.Threading.Tasks;");
            }

            strFile.AppendLine("using UnityEngine;");
            strFile.AppendLine("using UnityEngine.UI;");
            strFile.AppendLine("using DGame;");
            strFile.AppendLine();
            strFile.AppendLine($"namespace {rules.NameSpace}");
            strFile.AppendLine("{");
            {
                strFile.AppendLine($"\tpublic partial class {className}");
                strFile.AppendLine("\t{");
                {
                    strFile.AppendLine("\t\t#region 事件");
                    strFile.AppendLine();
                    strFile.Append(strCallback.ToString());
                    strFile.AppendLine($"\t\t#endregion");
                }
                strFile.AppendLine("\t}");
            }
            strFile.AppendLine("}");

            script = strFile.ToString();
            return true;
        }

        private static void WriteImpCSharpScript(string fileName, string impSavePath, string script)
        {
            string path = impSavePath.Replace("\\", "/");
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
            var filePath = Path.Combine(path, fileName).Replace("\\", "/");

            if (File.Exists(filePath))
            {
                Debug.LogWarning("相关实现类脚本已生成，再次生成跳过");
                return;
            }

            File.WriteAllText(filePath, script, Encoding.UTF8);
            AssetDatabase.Refresh();
        }

        private static void AutoImpErgodic(Transform transform, GenerationRules rules, StringBuilder strCallback, bool isUniTask)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteAutoImpScript(child, rules, strCallback, isUniTask);
                // 跳过 "m_item"
                if (child.name.StartsWith(rules.WidgetPrefix))
                {
                    continue;
                }

                AutoImpErgodic(child, rules, strCallback, isUniTask);
            }
        }

        private static void WriteAutoImpScript(Transform child, GenerationRules rules, StringBuilder strCallback, bool isUniTask)
        {
            if (!rules.TryResolveField(child, out var rule, out _, out var varName))
            {
                return;
            }
            WriteEvent(rules, rule.componentName, varName, isUniTask, EventOutput.PartialImplementation, strCallback);
        }

        #endregion
        
        #region GenerateUIComponent

        public static bool GenerateUIComponentScript()
        {
            var root = Selection.activeTransform;

            if (root == null)
            {
                return false;
            }

            var rules = GenerationRules.Capture();
            if (rules == null)
            {
                Debug.LogError(MissingRulesError, null);
                return false;
            }
            var collected = new List<Component>();
            ErgodicUIComponent(root, collected, rules);
            if (rules.Failed)
            {
                return false;
            }

            var uiComponent = AddComponent2Window();
            if (uiComponent == null)
            {
                return false;
            }

            for (int i = 0; i < collected.Count; i++)
            {
                uiComponent.AddComponent(collected[i]);
            }
            MarkTargetDirty(root.gameObject);
            AssetDatabase.Refresh();
            return true;
        }

        private static void ErgodicUIComponent(Transform transform, List<Component> collected, GenerationRules rules)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteScriptUIComponent(child, collected, rules);

                // 跳过 "m_item"
                if (child.name.StartsWith(rules.WidgetPrefix))
                {
                    continue;
                }

                ErgodicUIComponent(child, collected, rules);
            }
        }

        private static void WriteScriptUIComponent(Transform child, List<Component> collected, GenerationRules rules)
        {
            string nodeName = child.name;
            if (!rules.TryMatchRule(nodeName, out var rule, out var componentName))
            {
                return;
            }
            if (!rules.TryGetVariableName(child, out _))
            {
                return;
            }

            if (rule.componentName == UIComponentName.GameObject || rule.isUIWidget)
            {
                var rectTransform = child.gameObject.GetComponent<RectTransform>();
                if (rectTransform == null)
                {
                    rules.Fail($"{child.name} 上未找到 RectTransform", child);
                    return;
                }
                collected.Add(rectTransform);
                return;
            }

            if (!TryResolveComponentType(rule.componentName, componentName, out var componentType))
            {
                rules.Fail($"未找到对应的组件类型: {componentName}", child);
                return;
            }

            var com = child.GetComponent(componentType);
            if (com == null)
            {
                rules.Fail($"{child.name} 上未找到组件: {componentType.FullName}", child);
                return;
            }
            collected.Add(com);
        }

        private static bool TryResolveComponentType(UIComponentName component, string componentName, out Type type)
        {
            type = GetComponentTypeFromEnumName(component);
            if (type == null)
            {
                type = GetComponentTypeFromEnumName(componentName);
            }
            return type != null;
        }

        private static Type GetComponentTypeFromEnumName(string enumName)
        {
            Type type = Type.GetType($"UnityEngine.{enumName}, UnityEngine");
            if (type != null) return type;

            type = Type.GetType($"UnityEngine.UI.{enumName}, UnityEngine.UI");
            if (type != null) return type;

            type = Type.GetType($"GameLogic.{enumName}, GameLogic");
            if (type != null) return type;

            type = Type.GetType(enumName);
            if (type != null) return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(enumName);
                if (type != null) return type;

                type = assembly.GetType($"UnityEngine.{enumName}");
                if (type != null) return type;

                type = assembly.GetType($"UnityEngine.UI.{enumName}");
                if (type != null) return type;

                type = assembly.GetType($"GameLogic.{enumName}");
                if (type != null) return type;
            }

            return null;
        }

        private static Type GetComponentTypeFromEnumName(UIComponentName enumName)
        {
            return enumName switch
            {
                UIComponentName.GameObject => typeof(GameObject),
                UIComponentName.Button => typeof(Button),
                UIComponentName.Toggle => typeof(Toggle),
                UIComponentName.Slider => typeof(Slider),
                UIComponentName.Text => typeof(Text),
                UIComponentName.Canvas => typeof(Canvas),
                UIComponentName.Image => typeof(Image),
                UIComponentName.RectTransform => typeof(RectTransform),
                UIComponentName.Transform => typeof(Transform),
                UIComponentName.AnimationCurve => typeof(AnimationCurve),
                UIComponentName.Scrollbar => typeof(Scrollbar),
                UIComponentName.ScrollRect => typeof(ScrollRect),
                UIComponentName.CanvasGroup => typeof(CanvasGroup),
                UIComponentName.InputField => typeof(InputField),
                UIComponentName.ToggleGroup => typeof(ToggleGroup),
                UIComponentName.RawImage => typeof(RawImage),
                UIComponentName.GridLayoutGroup => typeof(GridLayoutGroup),
                UIComponentName.HorizontalLayoutGroup => typeof(HorizontalLayoutGroup),
                UIComponentName.VerticalLayoutGroup => typeof(VerticalLayoutGroup),
                UIComponentName.Dropdown => typeof(Dropdown),
#if TextMeshPro
                UIComponentName.TMP_InputField => typeof(TMP_InputField),
                UIComponentName.TMP_Dropdown => typeof(TMP_Dropdown),
                UIComponentName.TextMeshProUGUI => typeof(TextMeshProUGUI),
#endif
                UIComponentName.Animator => typeof(Animator),
                UIComponentName.Animation => typeof(Animation),
                _ => null,
            };
        }

        private static UIBindComponent AddComponent2Window()
        {
            var root = Selection.activeTransform;

            if (root == null)
            {
                Debug.LogWarning("请先选中一个物体，再进行脚本生成");
                return null;
            }

            GameObject rootObj = root.gameObject;

            var compt = rootObj.GetComponent<UIBindComponent>();

            if (compt == null)
            {
                compt = rootObj.AddComponent<UIBindComponent>();
            }

            compt.Clear();
            return compt;
        }

        private static void MarkTargetDirty(GameObject target)
        {
            if (target == null) return;
            EditorUtility.SetDirty(target);

            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(stage.scene);
                Debug.Log($"<color=#1E90FF>已更新预制体 {target.name} 的组件绑定，请按 Ctrl+S 保存预制体。</color>");
                return;
            }

            if (target.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(target.scene);
                Debug.Log($"<color=#1E90FF>已更新 {target.name} 的组件绑定，改动仅作用于当前场景实例；如需写回预制体，请在 Overrides 面板确认后 Apply，或打开预制体手动保存。</color>");
            }
        }

        #endregion
    }
}
