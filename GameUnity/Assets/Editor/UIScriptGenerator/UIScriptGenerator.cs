using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    public partial class UIScriptGenerator
    {
        private const string GAP = "/";
        private const string MissingRulesError = "UIScriptGeneratorSettings 未加载或规则为空，无法生成";
        private static TextEditor m_textEditor = new TextEditor();

        [MenuItem("GameObject/ScriptGenerator/UIProperty", priority = 41)]
        public static void MemberProperty()
        {
            Generate(false);
        }

        [MenuItem("GameObject/ScriptGenerator/UIProperty", true, priority = 41)]
        public static bool ValidateMemberProperty()
        {
            return !UIScriptGeneratorSettings.Instance.UseBindComponent;
        }


        [MenuItem("GameObject/ScriptGenerator/UIProperty - UniTask", priority = 43)]
        public static void MemberPropertyUniTask()
        {
            Generate(false, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIProperty - UniTask", true, priority = 41)]
        public static bool ValidateMemberPropertyUniTask()
        {
            return !UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListener", priority = 42)]
        public static void MemberPropertyAndListener()
        {
            Generate(true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListener", true, priority = 41)]
        public static bool ValidateMemberPropertyAndListener()
        {
            return !UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListener - UniTask", priority = 44)]
        public static void MemberPropertyAndListenerUniTask()
        {
            Generate(true, true);
        }

        [MenuItem("GameObject/ScriptGenerator/UIPropertyAndListener - UniTask", true, priority = 41)]
        public static bool ValidateMemberPropertyAndListenerUniTask()
        {
            return !UIScriptGeneratorSettings.Instance.UseBindComponent;
        }

        private static void Generate(bool includeListener, bool isUniTask = false)
        {
            var root = Selection.activeTransform;

            if (root == null)
            {
                return;
            }

            var context = new GenerationContext(isUniTask);
            if (context.Rules == null)
            {
                Debug.LogError(MissingRulesError, null);
                return;
            }

            var widgetPrefix = context.Rules.WidgetPrefix;
            bool isWidget = root.name.StartsWith(widgetPrefix);
            string className = isWidget ? root.name.Replace(widgetPrefix, string.Empty) : root.name;
            if (!GenerationRules.IsValidIdentifier(className))
            {
                Debug.LogError($"类名 \"{className}\" 不是合法的 C# 标识符", Selection.activeTransform);
                return;
            }

            Ergodic(root, root, context);
            if (context.Rules.Failed)
            {
                return;
            }
            StringBuilder strFile = new StringBuilder();

            if (includeListener)
            {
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
                strFile.AppendLine($"namespace {context.Rules.NameSpace}");
                strFile.AppendLine("{");
                strFile.AppendLine($"\tclass {className} : {(isWidget ? "UIWidget" : "UIWindow")}");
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
            Debug.Log($"<color=#1E90FF>脚本已生成到剪贴板，请自行Ctl+V粘贴</color>");
        }

        private static void Ergodic(Transform root, Transform transform, GenerationContext context)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                WriteScript(root, child, context);

                // 跳过 "m_item"
                if (child.name.StartsWith(context.Rules.WidgetPrefix))
                {
                    continue;
                }
                Ergodic(root, child, context);
            }
        }

        private static void WriteScript(Transform root, Transform child, GenerationContext context)
        {
            if (!context.Rules.TryResolveField(child, out var rule, out var componentName, out var varName))
            {
                return;
            }
            string varPath = GetRelativePath(child, root);
            context.Variables.AppendLine($"\t\tprivate {componentName} {varName};");
            switch (rule.componentName)
            {
                case UIComponentName.GameObject:
                    context.Bindings.AppendLine($"\t\t\t{varName} = FindChild(\"{varPath}\").gameObject;");
                    break;
                case UIComponentName.Transform:
                    context.Bindings.AppendLine($"\t\t\t{varName} = FindChild(\"{varPath}\");");
                    break;
                case UIComponentName.AnimationCurve:
                    // context.Bindings.Append($"\t\t\t{varName} = FindChildComponent<AnimCurveObject>(\"{varPath}\").m_animCurve;\n");
                    context.Bindings.AppendLine($"\t\t\t{varName} = FindChildComponent<AnimationCurve>(\"{varPath}\");");
                    break;
                default:
                    if (rule.isUIWidget)
                    {
                        context.Bindings.AppendLine($"\t\t\t{varName} = CreateWidget<{componentName}>(\"{varPath}\");");
                        return;
                    }
                    context.Bindings.AppendLine($"\t\t\t{varName} = FindChildComponent<{componentName}>(\"{varPath}\");");
                    break;
            }

            WriteEvent(context.Rules, rule.componentName, varName, context.IsUniTask, EventOutput.Inline,
                context.Callbacks, context.Listeners);
        }

        private enum EventOutput
        {
            Inline,
            PartialDeclaration,
            PartialImplementation
        }

        private static void WriteEvent(GenerationRules rules, UIComponentName component, string varName,
            bool isUniTask, EventOutput output, StringBuilder callbacks, StringBuilder listeners = null)
        {
            string funcName, eventName, parameters;
            switch (component)
            {
                case UIComponentName.Button:
                    funcName = rules.GetEventName(varName, component, "OnClick", "Btn");
                    eventName = "onClick";
                    parameters = string.Empty;
                    break;
                case UIComponentName.Toggle:
                    funcName = rules.GetEventName(varName, component, "OnToggle", "Change");
                    eventName = "onValueChanged";
                    parameters = "bool isOn";
                    break;
                case UIComponentName.Slider:
                    funcName = rules.GetEventName(varName, component, "OnSlider", "Change");
                    eventName = "onValueChanged";
                    parameters = "float value";
                    break;
                default:
                    return;
            }

            bool asyncButton = isUniTask && component == UIComponentName.Button;
            if (output != EventOutput.PartialImplementation)
            {
                var listener = asyncButton ? $"UniTask.UnityAction({funcName})" : funcName;
                listeners.AppendLine($"\t\t\t{varName}.{eventName}.AddListener({listener});");
            }

            var partialModifier = output == EventOutput.Inline ? string.Empty : "partial ";
            var asyncModifier = asyncButton && output != EventOutput.PartialDeclaration ? "async " : string.Empty;
            var returnType = asyncButton ? "UniTaskVoid" : "void";
            var signature = $"\t\tprivate {asyncModifier}{partialModifier}{returnType} {funcName}({parameters})";
            if (output == EventOutput.PartialDeclaration)
            {
                callbacks.AppendLine(signature + ";");
            }
            else
            {
                callbacks.AppendLine(signature);
                callbacks.AppendLine("\t\t{");
                if (asyncButton)
                {
                    callbacks.AppendLine("\t\t\tawait UniTask.Yield();");
                }
                callbacks.AppendLine("\t\t}");
            }
            callbacks.AppendLine();
        }

        private static string GetRelativePath(Transform child, Transform root)
        {
            StringBuilder path = new StringBuilder();
            path.Append(child.name);
            Transform current = child;
            while (current.parent != null && current.parent != root)
            {
                current = current.parent;
                path.Insert(0, GAP);
                path.Insert(0, current.name);
            }
            return path.ToString();
        }

        private sealed class GenerationContext
        {
            public readonly GenerationRules Rules = GenerationRules.Capture();
            public readonly StringBuilder Variables = new StringBuilder();
            public readonly StringBuilder Bindings = new StringBuilder();
            public readonly StringBuilder Listeners = new StringBuilder();
            public readonly StringBuilder Callbacks = new StringBuilder();
            public readonly bool IsUniTask;
            public int BindIndex;

            public GenerationContext(bool isUniTask)
            {
                IsUniTask = isUniTask;
            }
        }

        private sealed class GenerationRules
        {
            private readonly UIScriptGenerateRuler[] m_rules;
            private readonly string[] m_variablePrefixes = new string[(int)UIFieldCodeStyle.Max];
            private readonly Dictionary<UIComponentName, string> m_eventStems = new Dictionary<UIComponentName, string>();
            private readonly HashSet<string> m_usedVariables = new HashSet<string>();
            private readonly HashSet<string> m_reportedErrors = new HashSet<string>();
            private readonly string m_fieldPrefix;
            public readonly string WidgetPrefix;
            public readonly string NameSpace;
            public bool Failed { get; private set; }

            public void Fail(string message, UnityEngine.Object context = null)
            {
                Failed = true;
                if (m_reportedErrors.Add(message))
                {
                    UnityEngine.Debug.LogError($"{message}（已中止本次 UI 脚本生成）", context);
                }
            }

            public static bool IsValidIdentifier(string name)
            {
                if (string.IsNullOrEmpty(name)) return false;
                if (!(char.IsLetter(name[0]) || name[0] == '_')) return false;
                for (int i = 1; i < name.Length; i++)
                {
                    var c = name[i];
                    if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
                }
                return true;
            }

            public static GenerationRules Capture()
            {
                var settings = UIScriptGeneratorSettings.Instance;
                return settings == null || settings.ScriptGenerateRulers == null || settings.ScriptGenerateRulers.Count == 0
                    ? null : new GenerationRules(settings);
            }

            private GenerationRules(UIScriptGeneratorSettings settings)
            {
                m_rules = settings.ScriptGenerateRulers.ToArray();
                m_fieldPrefix = UIScriptGeneratorSettings.GetPrefixNameByCodeStyle(settings.CodeStyle);
                WidgetPrefix = m_fieldPrefix + settings.WidgetName;
                NameSpace = settings.NameSpace;
                for (int i = 0; i < m_variablePrefixes.Length; i++)
                {
                    m_variablePrefixes[i] = UIScriptGeneratorSettings.GetPrefixNameByCodeStyle((UIFieldCodeStyle)i);
                }
            }

            public bool TryMatchRule(string nodeName, out UIScriptGenerateRuler rule, out string componentName)
            {
                foreach (var candidate in m_rules)
                {
                    if (nodeName.StartsWith(candidate.uiElementRegex))
                    {
                        rule = candidate;
                        componentName = rule.componentName.ToString();
                        return !string.IsNullOrEmpty(componentName);
                    }
                }
                rule = null;
                componentName = null;
                return false;
            }

            public bool TryResolveField(Transform node, out UIScriptGenerateRuler rule, out string componentName,
                out string varName)
            {
                var nodeName = node.name;
                varName = null;
                return TryMatchRule(nodeName, out rule, out componentName) && TryGetVariableName(node, out varName);
            }

            public bool TryGetVariableName(Transform node, out string varName)
            {
                var nodeName = node.name;
                var prefix = FindVariablePrefix(nodeName);
                varName = prefix == null ? nodeName : m_fieldPrefix + nodeName.Substring(prefix.Length);
                if (!IsValidIdentifier(varName))
                {
                    Fail($"节点名 \"{nodeName}\" 不能生成合法的 C# 标识符（结果为 \"{varName}\"）", node);
                    return false;
                }
                if (!m_usedVariables.Add(varName))
                {
                    Fail($"节点名 \"{nodeName}\" 生成重复字段 \"{varName}\"，请检查是否有重名节点", node);
                    return false;
                }
                return true;
            }

            public string GetEventName(string varName, UIComponentName component, string actionPrefix, string actionSuffix)
            {
                var prefix = FindVariablePrefix(varName);
                if (prefix == null)
                {
                    return varName;
                }
                if (!m_eventStems.TryGetValue(component, out var stem))
                {
                    stem = UIScriptGeneratorSettings.GetUIComponentWithoutPrefixName(component, m_rules);
                    m_eventStems.Add(component, stem);
                }
                var head = prefix + stem;
                var core = varName.StartsWith(head, System.StringComparison.Ordinal)
                    ? varName.Substring(head.Length)
                    : varName;
                return $"{actionPrefix}{core}{actionSuffix}";
            }

            private string FindVariablePrefix(string varName)
            {
                if (string.IsNullOrEmpty(varName))
                {
                    return null;
                }
                foreach (var prefix in m_variablePrefixes)
                {
                    if (varName.StartsWith(prefix))
                    {
                        return prefix;
                    }
                }
                return null;
            }
        }
    }
}
