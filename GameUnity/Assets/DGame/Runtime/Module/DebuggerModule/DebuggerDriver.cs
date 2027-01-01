using System.Collections.Generic;
using UnityEngine;

namespace DGame
{
    [DisallowMultipleComponent]
    public sealed partial class DebuggerDriver : MonoBehaviour
    {
        private static DebuggerDriver m_instance;
        public static DebuggerDriver Instance => m_instance;

        /// <summary>
        /// 默认调试器漂浮框大小
        /// </summary>
        internal static readonly Rect DefaultIconRect = new Rect(10f, 10f, 156f, 44f);

        /// <summary>
        /// 默认调试器窗口大小
        /// </summary>
        internal static readonly Rect DefaultWindowRect = new Rect(10f, 10f, 640f, 640f);

        /// <summary>
        /// 默认调试器窗口缩放比例
        /// </summary>
        internal static readonly float DefaultWindowScale = 1.5f;

        private static TextEditor m_textEditor;
        private IDebuggerModule m_debuggerModule;
        private const float MinWindowWidth = 400f;
        private const float MinWindowHeight = 400f;
        private const float HoldSeconds = 0.35f;
        private const float TapSlop = 6f;
        private Rect m_drawRect;
        private readonly GUIContent m_tabContent = new GUIContent();
        private float[] m_tabWidths = new float[12];
        private Rect m_iconRect = DefaultIconRect;
        private Rect m_windowRect = DefaultWindowRect;
        private float m_windowScale = DefaultWindowScale;
        private bool m_iconPointerDown;
        private bool m_iconPointerMoved;
        private float m_pressTime;
        private Vector2 m_pointerStart;
        private Vector2 m_iconStart;
#if ENABLE_INPUT_SYSTEM
        private UnityEngine.InputSystem.Pointer m_pressedPointer;
#endif

        [SerializeField] private GUISkin reporterScrollerSkin;

        [SerializeField] [InspectorName("调试窗口开启模式")] private DebuggerActiveWindowType activeWindowType = DebuggerActiveWindowType.AlwaysOpen;

        public DebuggerActiveWindowType ActiveWindowType => activeWindowType;

        [SerializeField] private bool m_showFullWindow = false;
        [SerializeField] private ConsoleWindow m_consoleWindow = new ConsoleWindow();

        private SystemInformationWindow m_systemInformationWindow = new SystemInformationWindow();
        private EnvironmentInformationWindow m_environmentInformationWindow = new EnvironmentInformationWindow();
        private ScreenInformationWindow m_screenInformationWindow = new ScreenInformationWindow();
        private GraphicsInformationWindow m_graphicsInformationWindow = new GraphicsInformationWindow();
        private InputSummaryInformationWindow m_inputSummaryInformationWindow = new InputSummaryInformationWindow();
        private InputTouchInformationWindow m_inputTouchInformationWindow = new InputTouchInformationWindow();
        private InputLocationInformationWindow m_inputLocationInformationWindow = new InputLocationInformationWindow();
        private InputAccelerationInformationWindow m_inputAccelerationInformationWindow = new InputAccelerationInformationWindow();
        private InputGyroscopeInformationWindow m_inputGyroscopeInformationWindow = new InputGyroscopeInformationWindow();
        private InputCompassInformationWindow m_inputCompassInformationWindow = new InputCompassInformationWindow();
        private SceneInformationWindow m_sceneInformationWindow = new SceneInformationWindow();
        private PathInformationWindow m_pathInformationWindow = new PathInformationWindow();
        private TimeInformationWindow m_timeInformationWindow = new TimeInformationWindow();
        private QualityInformationWindow m_qualityInformationWindow = new QualityInformationWindow();
        private RuntimeMemorySummaryWindow m_runtimeMemorySummaryWindow = new RuntimeMemorySummaryWindow();
        private RuntimeMemoryInformationWindow<UnityEngine.Object> m_runtimeMemoryAllInformationWindow = new RuntimeMemoryInformationWindow<UnityEngine.Object>();
        private RuntimeMemoryInformationWindow<Texture> m_runtimeMemoryTextureInformationWindow = new RuntimeMemoryInformationWindow<Texture>();
        private RuntimeMemoryInformationWindow<Mesh> m_runtimeMemoryMeshInformationWindow = new RuntimeMemoryInformationWindow<Mesh>();
        private RuntimeMemoryInformationWindow<Material> m_runtimeMemoryMaterialInformationWindow = new RuntimeMemoryInformationWindow<Material>();
        private RuntimeMemoryInformationWindow<Shader> m_runtimeMemoryShaderInformationWindow = new RuntimeMemoryInformationWindow<Shader>();
        private RuntimeMemoryInformationWindow<AnimationClip> m_runtimeMemoryAnimationClipInformationWindow = new RuntimeMemoryInformationWindow<AnimationClip>();
        private RuntimeMemoryInformationWindow<AudioClip> m_runtimeMemoryAudioClipInformationWindow = new RuntimeMemoryInformationWindow<AudioClip>();
        private RuntimeMemoryInformationWindow<Font> m_runtimeMemoryFontInformationWindow = new RuntimeMemoryInformationWindow<Font>();
        private RuntimeMemoryInformationWindow<TextAsset> m_runtimeMemoryTextAssetInformationWindow = new RuntimeMemoryInformationWindow<TextAsset>();
        private RuntimeMemoryInformationWindow<ScriptableObject> m_runtimeMemoryScriptableObjectInformationWindow = new RuntimeMemoryInformationWindow<ScriptableObject>();
        private ObjectPoolInformationWindow m_objectPoolInformationWindow = new ObjectPoolInformationWindow();
        private GameObjectPoolInformationWindow m_gameObjectPoolInformationWindow = new GameObjectPoolInformationWindow();
        private MemoryPoolPoolInformationWindow m_memoryPoolPoolInformationWindow = new MemoryPoolPoolInformationWindow();
        private ProfilerInformationWindow m_profilerInformationWindow = new ProfilerInformationWindow();

        private SettingsWindow m_settingsWindow = new SettingsWindow();

        private FpsCounter m_fpsCounter;

        private GameObject m_eventSystem;

        private bool m_activeWindow;

        public bool ActiveWindow
        {
            get => m_debuggerModule.ActiveWindow;
            set=> enabled = m_debuggerModule.ActiveWindow = value;
        }

        public bool ShowFullWindow
        {
            get => m_showFullWindow;
            set
            {
                if (m_eventSystem != null)
                {
                    m_eventSystem.SetActive(!value);
                }
                m_iconPointerDown = false;
                m_showFullWindow = value;
            }
        }

        public Rect IconRect { get => m_iconRect; set => m_iconRect = value; }
        public Rect WindowRect { get => m_windowRect; set => m_windowRect = value; }
        public float WindowScale { get => m_windowScale; set => m_windowScale = value; }

        private void Awake()
        {
            switch (activeWindowType)
            {
                case DebuggerActiveWindowType.AlwaysOpen:
                    m_activeWindow = true;
                    break;

                case DebuggerActiveWindowType.OnlyOpenWhenDevelopment:
                    m_activeWindow = Debug.isDebugBuild;
                    break;

                case DebuggerActiveWindowType.OnlyOpenInEditor:
                    m_activeWindow = Application.isEditor;
                    break;

                default:
                    m_activeWindow = false;
                    break;
            }

            if (!m_activeWindow)
            {
                Destroy(gameObject);
            }

            m_instance = this;
            m_textEditor = new TextEditor();
            m_instance.gameObject.name = $"[{nameof(DebuggerDriver)}]";
            m_eventSystem = GameObject.Find("EventSystem");
        }

        private void Start()
        {
            Initialize();

            RegisterDebuggerWindow("Console", m_consoleWindow);
            RegisterDebuggerWindow("Information/System", m_systemInformationWindow);
            RegisterDebuggerWindow("Information/Environment", m_environmentInformationWindow);
            RegisterDebuggerWindow("Information/Screen", m_screenInformationWindow);
            RegisterDebuggerWindow("Information/Graphics", m_graphicsInformationWindow);
            RegisterDebuggerWindow("Information/Input/Summary", m_inputSummaryInformationWindow);
            RegisterDebuggerWindow("Information/Input/Touch", m_inputTouchInformationWindow);
            RegisterDebuggerWindow("Information/Input/Location", m_inputLocationInformationWindow);
            RegisterDebuggerWindow("Information/Input/Acceleration", m_inputAccelerationInformationWindow);
            RegisterDebuggerWindow("Information/Input/Gyroscope", m_inputGyroscopeInformationWindow);
            RegisterDebuggerWindow("Information/Input/Compass", m_inputCompassInformationWindow);
            RegisterDebuggerWindow("Information/Other/Scene", m_sceneInformationWindow);
            RegisterDebuggerWindow("Information/Other/Path", m_pathInformationWindow);
            RegisterDebuggerWindow("Information/Other/Time", m_timeInformationWindow);
            RegisterDebuggerWindow("Information/Other/Quality", m_qualityInformationWindow);
            RegisterDebuggerWindow("Profiler/Summary", m_profilerInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Summary", m_runtimeMemorySummaryWindow);
            RegisterDebuggerWindow("Profiler/Memory/All", m_runtimeMemoryAllInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Texture", m_runtimeMemoryTextureInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Mesh", m_runtimeMemoryMeshInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Material", m_runtimeMemoryMaterialInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Shader", m_runtimeMemoryShaderInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/AnimationClip", m_runtimeMemoryAnimationClipInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/AudioClip", m_runtimeMemoryAudioClipInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/Font", m_runtimeMemoryFontInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/TextAsset", m_runtimeMemoryTextAssetInformationWindow);
            RegisterDebuggerWindow("Profiler/Memory/ScriptableObject", m_runtimeMemoryScriptableObjectInformationWindow);
            RegisterDebuggerWindow("Profiler/Object Pool", m_objectPoolInformationWindow);
            RegisterDebuggerWindow("Profiler/GameObject Pool", m_gameObjectPoolInformationWindow);
            RegisterDebuggerWindow("Profiler/Reference Pool", m_memoryPoolPoolInformationWindow);
            RegisterDebuggerWindow("Other/Settings", m_settingsWindow);

            ActiveWindow = m_activeWindow;
        }

        private void Update()
        {
            m_fpsCounter?.Update(GameTime.DeltaTime, GameTime.UnscaledDeltaTime);
            if (m_debuggerModule == null || !ActiveWindow)
            {
                return;
            }
            if (!ShowFullWindow)
            {
                UpdateIconPress();
            }
#if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null)
            {
                return;
            }
            if (keyboard.f8Key.wasPressedThisFrame)
            {
                ShowFullWindow = !ShowFullWindow;
            }
            if (!ShowFullWindow)
            {
                return;
            }

            IDebuggerWindowGroup root = m_debuggerModule.DebuggerWindowRoot;
            if (keyboard.f9Key.wasPressedThisFrame)
            {
                NextTab(root);
            }
            if (keyboard.f10Key.wasPressedThisFrame && root.SelectedWindow is IDebuggerWindowGroup child)
            {
                NextTab(child);
            }
#endif
        }

        private static void NextTab(IDebuggerWindowGroup group)
        {
            if (group.DebuggerWindowCount > 1)
            {
                SelectTab(group, (group.SelectedIndex + 1) % group.DebuggerWindowCount);
            }
        }

        private static void SelectTab(IDebuggerWindowGroup group, int index)
        {
            if (group.SelectedIndex == index)
            {
                return;
            }
            group.SelectedWindow?.OnExit();
            group.SelectedIndex = index;
            group.SelectedWindow?.OnEnter();
        }

        private void OnGUI()
        {
            if (m_debuggerModule == null || !m_debuggerModule.ActiveWindow)
            {
                return;
            }

            GUISkin cachedGuiSkin = GUI.skin;
            Matrix4x4 cachedMatrix = GUI.matrix;
            bool expanded = m_showFullWindow;
            try
            {
                DebuggerStyles.Initialize(reporterScrollerSkin != null ? reporterScrollerSkin : cachedGuiSkin);
                GUI.skin = DebuggerStyles.Skin;

                // 只适配本次显示，旋转屏幕或缩小 Game 视图时保留用户设置的尺寸和比例。
                float scale = DisplayScale;
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                Vector2 viewport = Screen.safeArea.size / scale;
                m_drawRect = expanded ? m_windowRect : m_iconRect;
                if (expanded)
                {
                    m_drawRect.width = Mathf.Clamp(m_drawRect.width, MinWindowWidth, Mathf.Max(MinWindowWidth, viewport.x - 20f));
                    m_drawRect.height = Mathf.Clamp(m_drawRect.height, MinWindowHeight, Mathf.Max(MinWindowHeight, viewport.y - 20f));
                }

                m_drawRect.position = ClampPosition(m_drawRect.position, m_drawRect.size, scale);
                // IMGUI 只需要当前实例的稳定 int 窗口标识，避免将 Unity 6 的 EntityId 强转成 int。
                int id = GetHashCode() & int.MaxValue;
                Rect result = expanded
                    ? GUILayout.Window(id, m_drawRect, DrawWindow, string.Empty, DebuggerStyles.WindowStyle,
                        GUILayout.Width(m_drawRect.width), GUILayout.Height(m_drawRect.height))
                    : GUI.Window(id, m_drawRect, DrawDebuggerWindowIcon, string.Empty, DebuggerStyles.IconStyle);

                if (expanded && result.position != m_drawRect.position && Event.current.rawType == EventType.MouseDrag)
                {
                    m_windowRect.position = ClampPosition(result.position, m_drawRect.size, scale);
                }
            }
            finally
            {
                GUI.matrix = cachedMatrix;
                GUI.skin = cachedGuiSkin;
            }
        }

        private void DrawDebuggerWindowIcon(int windowID)
        {
            m_consoleWindow.RefreshCount();
            Rect bounds = new Rect(Vector2.zero, m_drawRect.size);
            bool hasIssue = m_consoleWindow.FatalCount + m_consoleWindow.ErrorCount + m_consoleWindow.WarningCount > 0;
            DrawFps(new Rect(10, 0, bounds.width - (hasIssue ? 43 : 20), bounds.height));

            if (hasIssue)
            {
                LogType level = m_consoleWindow.FatalCount > 0 ? LogType.Exception :
                    m_consoleWindow.ErrorCount > 0 ? LogType.Error : LogType.Warning;
                Color color = m_consoleWindow.GetLogStringColor(level);
                Rect alert = new Rect(bounds.width - 28, bounds.center.y - 9, 18, 18);
                DebuggerStyles.DrawRect(alert, Color.Lerp(DebuggerStyles.BackgroundColor, color, 0.24f), 6);
                string mark = level == LogType.Exception ? "!" : level == LogType.Error ? "E" : "W";
                GUI.Label(alert, DebuggerStyles.ColorText(mark, color), DebuggerStyles.BadgeStyle);
            }

            if (m_iconPointerDown)
            {
                float progress = Mathf.Clamp01((Time.realtimeSinceStartup - m_pressTime) / HoldSeconds);
                DebuggerStyles.DrawRect(new Rect(12, bounds.height - 5, (bounds.width - 24) * progress, 2),
                    DebuggerStyles.PrimaryColor, 1);
            }
        }

        private float DisplayScale => Mathf.Min(Mathf.Max(0.5f, m_windowScale),
            Mathf.Min(Screen.safeArea.width / MinWindowWidth, Screen.safeArea.height / MinWindowHeight));

        private static Vector2 ClampPosition(Vector2 position, Vector2 size, float scale)
        {
            Rect safe = Screen.safeArea;
            Vector2 min = new Vector2(safe.xMin, Screen.height - safe.yMax) / scale;
            Vector2 max = min + safe.size / scale - size;
            return Vector2.Max(min, Vector2.Min(position, max));
        }

        private void UpdateIconPress()
        {
#if ENABLE_INPUT_SYSTEM
            var pointer = m_iconPointerDown ? m_pressedPointer : UnityEngine.InputSystem.Pointer.current;
            if (pointer == null || !pointer.added)
            {
                m_iconPointerDown = false;
                return;
            }
            Vector2 position = pointer.position.ReadValue();
            bool pressed = pointer.press.wasPressedThisFrame;
            bool released = pointer.press.wasReleasedThisFrame;
            if (m_iconPointerDown && !pointer.press.isPressed && !released)
            {
                m_iconPointerDown = false;
                return;
            }
#else
            Vector2 position = Input.mousePosition;
            bool pressed = Input.GetMouseButtonDown(0);
            bool released = Input.GetMouseButtonUp(0);
#endif
            if (!m_iconPointerDown && !pressed)
            {
                return;
            }
            float scale = DisplayScale;
            position = new Vector2(position.x, Screen.height - position.y) / scale;
            if (!m_iconPointerDown)
            {
                if (!m_drawRect.Contains(position))
                {
                    return;
                }
                m_iconPointerDown = true;
                m_iconPointerMoved = false;
                m_pressTime = Time.realtimeSinceStartup;
                m_pointerStart = position;
                m_iconStart = m_drawRect.position;
#if ENABLE_INPUT_SYSTEM
                m_pressedPointer = pointer;
#endif
            }

            Vector2 delta = position - m_pointerStart;
            m_iconPointerMoved |= delta.sqrMagnitude > TapSlop * TapSlop;
            bool held = Time.realtimeSinceStartup - m_pressTime >= HoldSeconds;
            if (held && m_iconPointerMoved)
            {
                m_iconRect.position = ClampPosition(m_iconStart + delta, m_iconRect.size, scale);
            }
            if (released)
            {
                m_iconPointerDown = false;
                if (held && m_iconPointerMoved)
                {
                    m_settingsWindow.SaveIconPosition();
                }
                else if (!held && !m_iconPointerMoved && m_drawRect.Contains(position))
                {
                    ShowFullWindow = true;
                }
            }
        }

        private void OnDisable()
        {
            m_iconPointerDown = false;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                m_iconPointerDown = false;
            }
        }

        private void DrawFps(Rect rect)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            float peak = 60f;
            int count = m_fpsCounter.SampleCount;
            int first = Mathf.Max(0, count - Mathf.FloorToInt((rect.width - 86f) / 4f));
            for (int i = first; i < count; i++)
            {
                peak = Mathf.Max(peak, m_fpsCounter.GetSample(i));
            }

            for (int i = first; i < count; i++)
            {
                float fps = m_fpsCounter.GetSample(i);
                float h = Mathf.Max(2f, 18f * fps / peak);
                float x = rect.xMax - 86f - (count - i) * 4f;
                Color color = DebuggerStyles.GetFpsColor(fps);
                color.a = Mathf.Lerp(0.36f, 1f, (float)(i - first + 1) / (count - first));
                DebuggerStyles.DrawRect(new Rect(x, rect.center.y + 9f - h, 3, h), color, 1f);
            }

            Color previous = GUI.contentColor;
            GUI.contentColor = DebuggerStyles.GetFpsColor(m_fpsCounter.CurrentFps);
            GUI.Label(new Rect(rect.xMax - 84, rect.y, 55, rect.height), m_fpsCounter.DisplayValue, DebuggerStyles.FpsStyle);
            GUI.contentColor = previous;
            GUI.Label(new Rect(rect.xMax - 24, rect.y + 2, 26, rect.height), "FPS", DebuggerStyles.CaptionStyle);
        }

        public void GetRecentLogs(List<LogNode> results)
        {
            m_consoleWindow.GetRecentLogs(results);
        }

        public void GetRecentLogs(List<LogNode> results, int count)
        {
            m_consoleWindow.GetRecentLogs(results, count);
        }

        private void DrawDebuggerWindowGroup(IDebuggerWindowGroup group)
        {
            string[] names = group.GetDebuggerWindowNames();
            if (names == null || names.Length == 0)
            {
                return;
            }

            bool root = group == m_debuggerModule.DebuggerWindowRoot;
            if (group.SelectedIndex < 0 || group.SelectedIndex >= names.Length)
            {
                group.SelectedIndex = 0;
                group.SelectedWindow?.OnEnter();
            }

            if (root || names.Length > 1)
            {
                SelectTab(group, DrawTabs(names, group.SelectedIndex, root));
                GUILayout.Space(root ? 12f : 6f);
            }

            if (group.SelectedWindow is IDebuggerWindowGroup child)
            {
                DrawDebuggerWindowGroup(child);
            }
            else
            {
                group.SelectedWindow?.OnDraw();
            }
        }

        private int DrawTabs(string[] names, int selected, bool root)
        {
            float available = m_drawRect.width - DebuggerStyles.Inset * 2f;
            GUIStyle style = root ? DebuggerStyles.TabStyle : DebuggerStyles.ToolbarButtonStyle;
            if (names.Length > m_tabWidths.Length)
            {
                m_tabWidths = new float[names.Length];
            }

            // 按实际字宽排版，较长的 GameObject Pool 和 ScriptableObject 不再挤进等宽格。
            for (int i = 0; i < names.Length; i++)
            {
                m_tabContent.text = names[i];
                m_tabWidths[i] = root ? 92f : Mathf.Ceil(style.CalcSize(m_tabContent).x) + 6f;
            }

            float height = root ? 40f : 32f;
            int first = 0;
            while (first < names.Length)
            {
                int end = first + 1;
                float rowWidth = m_tabWidths[first];
                while (end < names.Length && rowWidth + m_tabWidths[end] <= available)
                {
                    rowWidth += m_tabWidths[end++];
                }

                Rect area = GUILayoutUtility.GetRect(1, height, GUILayout.ExpandWidth(true));
                float extra = (available - rowWidth) / (end - first);
                float x = area.x;
                for (int i = first; i < end; i++)
                {
                    float width = m_tabWidths[i] + extra;
                    Rect cell = new Rect(x, area.y, width, height);
                    x += width;
                    if (DrawTab(cell, names[i], i == selected, style, root))
                    {
                        selected = i;
                    }
                }
                first = end;
            }
            return selected;
        }

        private bool DrawTab(Rect cell, string title, bool selected, GUIStyle style, bool root)
        {
            if (root)
            {
                if (title == "Other" && m_debuggerModule.GetDebuggerWindow(title) is IDebuggerWindowGroup other
                    && other.DebuggerWindowCount == 1 && other.GetDebuggerWindowNames()[0] == "Settings")
                {
                    title = "Settings";
                }
                DebuggerStyles.DrawRect(new Rect(cell.x, cell.yMax - 1f, cell.width, 1f), DebuggerStyles.BorderColor);
                if (selected)
                {
                    DebuggerStyles.DrawRect(new Rect(cell.x, cell.yMax - 2, cell.width, 2), DebuggerStyles.PrimaryColor, 1);
                }
            }
            else
            {
                cell = new Rect(cell.x + 1, cell.y + 1, cell.width - 2, cell.height - 2);
            }
            return GUI.Toggle(cell, selected, title, style);
        }

        private void DrawWindow(int windowID)
        {
            Rect header = GUILayoutUtility.GetRect(1, 36, GUILayout.ExpandWidth(true));
            DrawBrand(header);
            float fpsWidth = Mathf.Min(180f, header.width - 242f);
            DrawFps(new Rect(header.xMax - fpsWidth - 46, header.y, fpsWidth, header.height));

            Rect minimize = new Rect(header.xMax - 30, header.y + 3, 30, 30);
            if (GUI.Button(minimize, GUIContent.none, DebuggerStyles.ButtonStyle))
            {
                ShowFullWindow = false;
            }
            DebuggerStyles.DrawRect(new Rect(minimize.x + 9, minimize.y + 14, 12, 2), DebuggerStyles.TextColor, 1);

            GUILayout.Space(4);
            DrawDebuggerWindowGroup(m_debuggerModule.DebuggerWindowRoot);
            DebuggerStyles.DrawTooltip(m_drawRect);
            GUI.DragWindow(new Rect(0, 0, m_drawRect.width, header.yMax + 4));
        }

        private static void DrawBrand(Rect header)
        {
            Rect mark = new Rect(header.x, header.center.y - 14, 28, 28);
            DebuggerStyles.DrawRect(mark, DebuggerStyles.PrimaryColor, 8);
            GUI.Label(mark, "<color=#0F141D><size=17>>_</size></color>", DebuggerStyles.BadgeStyle);
            GUI.Label(new Rect(header.x + 38, header.y, 170, header.height), "DGame Debugger", DebuggerStyles.TitleStyle);
        }

        private void OnDestroy()
        {
            if (m_instance == this)
            {
                DebuggerStyles.Dispose();
                m_instance = null;
            }
            Utility.PlayerPrefsUtil.Save();
        }

        private void Initialize()
        {
            m_debuggerModule = ModuleSystem.GetModule<IDebuggerModule>();

            if (m_debuggerModule == null)
            {
                DLogger.Fatal("DebuggerModule无效");
                return;
            }

            m_fpsCounter = new FpsCounter(Constant.DEFAULT_DEBUGGER_WINDOW_FPS_UPDATE_INTERVAL);
        }

        public void RegisterDebuggerWindow(string path, IDebuggerWindow debuggerWindow, params object[] args)
        {
            m_debuggerModule.RegisterDebuggerWindow(path, debuggerWindow, args);
        }

        public bool UnRegisterDebuggerWindow(string path)
        {
            return m_debuggerModule.UnRegisterDebuggerWindow(path);
        }

        public IDebuggerWindow GetDebuggerWindow(string path)
        {
            return m_debuggerModule.GetDebuggerWindow(path);
        }

        public bool SelectDebuggerWindow(string path)
        {
            return m_debuggerModule.SelectDebuggerWindow(path);
        }

        public void ResetWindowLayout()
        {
            IconRect = DefaultIconRect;
            WindowRect = DefaultWindowRect;
            WindowScale = DefaultWindowScale;
        }

        private static void CopyToClipboard(string content)
        {
            m_textEditor.text = content;
            m_textEditor.OnFocus();
            m_textEditor.Copy();
            m_textEditor.text = string.Empty;
        }
    }
}
