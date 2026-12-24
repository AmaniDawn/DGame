using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using UnityEditor;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Named to avoid clashing with <see cref="UnityEditor.MenuCommand"/>. Lists through the internal
    /// <c>Menu.GetMenuItems</c> by reflection, which includes native menus that have no [MenuItem].
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class MenuItemCommand
    {
        const string Group = "editor";
        const string k_QuitMenuPath = "File/Exit";

        [CliGroupCommand(Group, "Execute an Editor menu item by path, or list available items when no path is given", MainThreadRequired = true, Tags = new[] { "editor" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode InvokeMenu(CommandContext cmd,
            [CliArg("path", "Menu item path to execute, e.g. \"Assets/Reimport All\". Omit to list available menu items.")] string path = "")
        {
            // No path → discovery mode: list the available menu items instead of executing.
            if (string.IsNullOrWhiteSpace(path))
            {
                var items = DiscoverMenuItems();
                foreach (var item in items)
                    cmd.Result.WriteRecord(new MenuItemResult { Path = item });
                cmd.Log.Info($"{items.Count} menu item(s) available.");
                return ExitCode.Success;
            }

            // File/Exit opens a save prompt for dirty scenes, which an unattended Editor silently cancels.
            if (string.Equals(path.Trim(), k_QuitMenuPath, StringComparison.OrdinalIgnoreCase))
            {
                cmd.Log.Error($"'{k_QuitMenuPath}' is not run through this command. Use '{CommandNames.EditorQuit}' " +
                    "(with --save or --discard when there are unsaved changes).");
                return ExitCode.InvalidUsage;
            }

            bool executed;
            try
            {
                executed = EditorApplication.ExecuteMenuItem(path);
            }
            catch (Exception ex)
            {
                cmd.Log.Error($"Failed to execute menu item '{path}': {ex.Message}");
                return ExitCode.Failed;
            }

            if (!executed)
            {
                cmd.Log.Error($"Menu item '{path}' was not found or is currently disabled. Run {CommandNames.EditorInvokeMenu} without a path to list the available items.");
                return ExitCode.NotFound;
            }

            cmd.Log.Info($"Executed menu item '{path}'.");
            cmd.Result.Write(new MenuItemResult { Path = path });
            return ExitCode.Success;
        }

        const BindingFlags k_All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // Reflection handles for the internal UnityEditor.Menu.GetMenuItems(string, bool, bool) API,
        // which returns an array of internal UnityEditor.ScriptingMenuItem. Resolved once and cached;
        // we read each item's `path` and `isSeparator` member (property or field, depending on the
        // Unity version). See FocusEditorCommand for the same reflect-into-internal-API approach.
        static MethodInfo s_GetMenuItems;
        static Func<object, string> s_GetPath;
        static Func<object, bool> s_GetIsSeparator;
        static bool s_Resolved;

        static void EnsureReflection()
        {
            if (s_Resolved)
                return;
            s_Resolved = true;

            var editorAsm = typeof(EditorApplication).Assembly;

            var menuType = editorAsm.GetType("UnityEditor.Menu");
            s_GetMenuItems = menuType?.GetMethod(
                "GetMenuItems", k_All, null, new[] { typeof(string), typeof(bool), typeof(bool) }, null);

            var itemType = editorAsm.GetType("UnityEditor.ScriptingMenuItem");
            s_GetPath = BuildAccessor<string>(itemType, "path", "m_Path");
            s_GetIsSeparator = BuildAccessor<bool>(itemType, "isSeparator", "m_IsSeparator");
        }

        /// <summary>
        /// Build a getter for a member that may be exposed as a property or a backing field, so the
        /// reflection survives the internal type's shape changing across Unity versions.
        /// </summary>
        static Func<object, T> BuildAccessor<T>(Type type, string propertyName, string fieldName)
        {
            var prop = type?.GetProperty(propertyName, k_All);
            if (prop != null)
                return o => (T)prop.GetValue(o);

            var field = type?.GetField(propertyName, k_All) ?? type?.GetField(fieldName, k_All);
            if (field != null)
                return o => (T)field.GetValue(o);

            return null;
        }

        // Standard top-level Editor menus. Unity defines these natively (no [MenuItem]), so they are
        // not discoverable from attributes; we seed them so their native children are enumerated.
        static readonly string[] k_NativeRoots =
        {
            "File", "Edit", "Assets", "GameObject", "Component", "Window", "Help"
        };

        /// <summary>
        /// Collect the distinct menu paths from the live Editor menu. <c>Menu.GetMenuItems</c> returns
        /// the full (recursive) set of items under a given root — including ones Unity defines
        /// natively — but it does not enumerate the roots themselves, and no internal API does. So we
        /// union the native roots above with the first path segment of every <c>[MenuItem]</c> (which
        /// surfaces custom/package roots), then expand each root through the internal API. The items
        /// always come from the live menu, so native entries are included.
        /// </summary>
        static List<string> DiscoverMenuItems()
        {
            EnsureReflection();

            if (s_GetMenuItems == null || s_GetPath == null)
                throw new InvalidOperationException(
                    "UnityEditor.Menu.GetMenuItems is unavailable in this Unity version.");

            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var root in CollectRoots())
                CollectItemsUnder(root, paths);

            return new List<string>(paths);
        }

        /// <summary>
        /// The top-level menu names to expand: the native roots, plus the first segment of every
        /// attributed menu item (covering custom/package menus). Component context menus
        /// (<c>CONTEXT/…</c>) are excluded, as they are not part of the main menu bar.
        /// </summary>
        static IEnumerable<string> CollectRoots()
        {
            var roots = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var r in k_NativeRoots)
                roots.Add(r);

            foreach (var method in TypeCache.GetMethodsWithAttribute<MenuItem>())
            {
                foreach (MenuItem attr in method.GetCustomAttributes(typeof(MenuItem), false))
                {
                    if (attr.validate || string.IsNullOrEmpty(attr.menuItem))
                        continue;

                    var slash = attr.menuItem.IndexOf('/');
                    var root = slash > 0 ? attr.menuItem.Substring(0, slash) : attr.menuItem;
                    if (root.StartsWith("CONTEXT", StringComparison.Ordinal))
                        continue;

                    roots.Add(root);
                }
            }

            return roots;
        }

        /// <summary>
        /// Append every non-separator menu path under <paramref name="root"/> to
        /// <paramref name="paths"/>. A root that isn't present in this Editor simply contributes
        /// nothing (the API returns an empty array).
        /// </summary>
        static void CollectItemsUnder(string root, SortedSet<string> paths)
        {
            if (!(s_GetMenuItems.Invoke(null, new object[] { root, false, false }) is Array items))
                return;

            foreach (var item in items)
            {
                if (item == null)
                    continue;
                if (s_GetIsSeparator != null && s_GetIsSeparator(item))
                    continue;

                var path = s_GetPath(item);
                if (string.IsNullOrEmpty(path))
                    continue;

                paths.Add(path);
            }
        }
    }

    /// <summary>
    /// A menu item of the <c>editor invoke_menu</c> command: the one it executed, or one record per
    /// available item when listing.
    /// </summary>
    [Serializable]
    class MenuItemResult
    {
        [JsonProperty("path")]
        public string Path { get; set; }
    }
}
