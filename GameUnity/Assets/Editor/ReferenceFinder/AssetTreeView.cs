using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

#if UNITY_6000_2_OR_NEWER
using TreeView = UnityEditor.IMGUI.Controls.TreeView<int>;
using TreeViewItem = UnityEditor.IMGUI.Controls.TreeViewItem<int>;
using TreeViewState = UnityEditor.IMGUI.Controls.TreeViewState<int>;
#endif

namespace DGame
{
    internal sealed class AssetTreeView : TreeView
    {
        private const float K_ICON_WIDTH = 18f;
        private const float K_ICON_HEIGHT = 24f;

        private readonly GUIStyle m_stateGuiStyle = new GUIStyle(EditorStyles.label)
            { alignment = TextAnchor.MiddleCenter };

        public AssetViewItem assetRoot;

        public AssetTreeView(TreeViewState state, MultiColumnHeader multiColumnHeader) : base(state, multiColumnHeader)
        {
            // 设置行高
            rowHeight = K_ICON_HEIGHT;
            multiColumnHeader.height = 26f;
            // 树形折叠箭头在第0列
            columnIndexForTreeFoldouts = 0;
            // 显示交替行背景色
            showAlternatingRowBackgrounds = true;
            // 不显示边框
            showBorder = false;
            // 折叠箭头垂直偏移
            customFoldoutYOffset = (K_ICON_HEIGHT - EditorGUIUtility.singleLineHeight) * 0.5f;
            // 图标前的额外空间
            extraSpaceBeforeIconAndLabel = K_ICON_WIDTH;
        }

        protected override TreeViewItem BuildRoot() => assetRoot;

        protected override bool DoesItemMatchSearch(TreeViewItem item, string search)
        {
            var data = (item as AssetViewItem)?.data;
            return data != null && (data.name.Contains(search, StringComparison.OrdinalIgnoreCase)
                                    || data.path.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        protected override void DoubleClickedItem(int id)
        {
            var item = FindItem(id, rootItem) as AssetViewItem;
            if (string.IsNullOrEmpty(item?.data?.path))
                return;

            var asset = AssetDatabase.LoadAssetAtPath<Object>(item.data.path);
            if (asset == null)
                return;

            EditorUtility.FocusProjectWindow();
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        protected override void ContextClickedItem(int id)
        {
            var item = FindItem(id, rootItem) as AssetViewItem;
            var path = item?.data?.path;
            if (string.IsNullOrEmpty(path))
                return;

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("复制路径"), false, () => EditorGUIUtility.systemCopyBuffer = path);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (!string.IsNullOrEmpty(guid))
                menu.AddItem(new GUIContent("复制 GUID"), false, () => EditorGUIUtility.systemCopyBuffer = guid);
            menu.ShowAsContext();
        }

        // 展开状态变化
        protected override void ExpandedStateChanged() => SortExpandItem();

        public void SortExpandItem()
        {
            // 无排序时直接返回
            if (SortHelper.CurSortType == SortType.None)
            {
                return;
            }

            // 获取所有展开项的ID
            IList<int> expandItemList = GetExpanded();

            // 对每个展开项的子项进行排序
            foreach (var i in expandItemList)
            {
                var item = (AssetViewItem)FindItem(i, rootItem);
                SortHelper.SortChild(item?.data);
            }
            // 标记需要更新树视图
            var curWindow = EditorWindow.GetWindow<ResourceReferenceInfo>();
            curWindow.needUpdateAssetTree = true;
        }

        public static MultiColumnHeaderState CreateDefaultMultiColumnHeaderState(float treeViewWidth, bool isDepend)
        {
            const float stateWidth = 88f;
            const float countWidth = 78f;
            // 为页边距和滚动条留出空间。窄窗时保留最小列宽，由树表横向滚动。
            float available = treeViewWidth - 44f - stateWidth - (isDepend ? 0f : countWidth);
            float nameWidth = Mathf.Clamp(available * 0.38f, 132f, 380f);
            List<MultiColumnHeaderState.Column> columns = new List<MultiColumnHeaderState.Column>()
            {
                new MultiColumnHeaderState.Column
                {
                    headerContent = new GUIContent("名称", "双击定位资源，右键复制路径或 GUID"),
                    headerTextAlignment = TextAlignment.Left,
                    sortedAscending = false,
                    width = nameWidth,
                    minWidth = 100f,
                    autoResize = false,
                    allowToggleVisibility = false,
                    canSort = true,
                    sortingArrowAlignment = TextAlignment.Right
                },
                new MultiColumnHeaderState.Column
                {
                    headerContent = new GUIContent("路径"),
                    headerTextAlignment = TextAlignment.Left,
                    sortedAscending = false,
                    width = Mathf.Max(140f, available - nameWidth),
                    minWidth = 110f,
                    autoResize = true,
                    allowToggleVisibility = false,
                    canSort = true,
                    sortingArrowAlignment = TextAlignment.Right
                },
                new MultiColumnHeaderState.Column
                {
                    headerContent = new GUIContent("缓存状态"),
                    headerTextAlignment = TextAlignment.Center,
                    width = stateWidth,
                    minWidth = 74f,
                    autoResize = false,
                    allowToggleVisibility = true,
                    canSort = false
                }
            };
            if (!isDepend)
            {
                columns.Add(new MultiColumnHeaderState.Column
                {
                    headerContent = new GUIContent("引用数量"),
                    headerTextAlignment = TextAlignment.Center,
                    width = countWidth,
                    minWidth = 64f,
                    autoResize = false,
                    allowToggleVisibility = true,
                    canSort = false
                });
            }
            MultiColumnHeaderState state = new MultiColumnHeaderState(columns.ToArray());
            return state;
        }

        protected override void RowGUI(RowGUIArgs args)
        {
            AssetViewItem item = (AssetViewItem)args.item;

            // 遍历所有可见列进行渲染
            for (int i = 0; i < args.GetNumVisibleColumns(); i++)
            {
                CellGUI(args.GetCellRect(i), item, (MyColumns)args.GetColumn(i), ref args);
            }
        }

        private void CellGUI(Rect cellRect, AssetViewItem item, MyColumns column, ref RowGUIArgs args)
        {
            // 垂直居中矩形
            CenterRectUsingSingleLineHeight(ref cellRect);

            switch (column)
            {
                case MyColumns.Name:
                    Rect iconRect = cellRect;
                    // 根据层级缩进
                    iconRect.x += GetContentIndent(item);
                    iconRect.width = K_ICON_WIDTH;
                    if (Event.current.type == EventType.Repaint && iconRect.xMax <= cellRect.xMax && !string.IsNullOrEmpty(item.data.path))
                    {
                        var icon = AssetDatabase.GetCachedIcon(item.data.path);
                        if (icon != null)
                            GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                    }

                    args.rowRect = cellRect;
                    // 调用基类渲染树形结构
                    base.RowGUI(args);
                    break;

                case MyColumns.Path:
                    DGameEditorGUI.Caption(cellRect, item.data.path, DGameEditorGUI.MutedLabel);
                    break;

                case MyColumns.State:
                    DrawState(cellRect, item.data.state);
                    break;

                case MyColumns.RefCount:
                    if (Event.current.type == EventType.Repaint)
                    {
                        m_stateGuiStyle.normal.textColor = DGameEditorGUI.Text;
                        GUI.Label(cellRect, ResourceReferenceInfo.Data.GetRefCount(item.data, (item.parent as AssetViewItem)?.data), m_stateGuiStyle);
                    }
                    break;
            }
        }

        private void DrawState(Rect cell, ReferenceFinderData.AssetState state)
        {
            var (text, color) = state switch
            {
                ReferenceFinderData.AssetState.Changed => ("已变更", DGameEditorGUI.Warning),
                ReferenceFinderData.AssetState.Missing => ("资源丢失", DGameEditorGUI.Error),
                ReferenceFinderData.AssetState.Invalid => ("无效", DGameEditorGUI.Warning),
                _ => ("正常", DGameEditorGUI.Accent)
            };
            m_stateGuiStyle.normal.textColor = color;
            GUI.Label(cell, text, m_stateGuiStyle);
        }

        private enum MyColumns
        {
            Name,
            Path,
            State,
            RefCount
        }
    }
}
