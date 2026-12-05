using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace NppXmlTreeviewPlugin.Forms
{
    /// <summary>
    ///     The open branches, the selection and the scroll position of a tree, kept to be applied to the
    ///     tree built again for the same document.
    ///     A node is recognised by its path from the root: for each level, the tag name, the DeltaKey
    ///     attribute and the rank among the siblings that share both.
    /// </summary>
    class TreeState
    {
        private const string KeyAttribute = "DeltaKey";

        // Control characters that XML does not allow, so they cannot be part of a name or a value.
        private const char LevelSeparator = '\u0001';
        private const char PartSeparator = '\u0002';

        private readonly HashSet<string> _openNodes = new HashSet<string>(StringComparer.Ordinal);
        private string _selectedNode;
        private string _topNode;

        /// <summary>
        ///     What the toggle button of the panel was showing.
        /// </summary>
        public bool AllExpanded { get; set; }

        public static TreeState Read(BinaryReader reader)
        {
            var state = new TreeState { AllExpanded = reader.ReadBoolean() };
            for (var count = reader.ReadInt32(); count > 0; count--)
            {
                state._openNodes.Add(reader.ReadString());
            }
            state._selectedNode = ReadOptional(reader);
            state._topNode = ReadOptional(reader);
            return state;
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(AllExpanded);
            writer.Write(_openNodes.Count);
            foreach (var key in _openNodes)
            {
                writer.Write(key);
            }
            // No key is empty: an empty string stands for none.
            writer.Write(_selectedNode ?? string.Empty);
            writer.Write(_topNode ?? string.Empty);
        }

        private static string ReadOptional(BinaryReader reader)
        {
            var value = reader.ReadString();
            return value.Length == 0 ? null : value;
        }

        public static TreeState Capture(TreeView treeView)
        {
            var state = new TreeState();
            var selected = treeView.SelectedNode;
            var top = treeView.TopNode;

            Visit(treeView.Nodes, string.Empty, (node, key) =>
            {
                if (node.IsExpanded)
                {
                    state._openNodes.Add(key);
                }
                if (node == selected)
                {
                    state._selectedNode = key;
                }
                if (node == top)
                {
                    state._topNode = key;
                }
            });

            return state;
        }

        /// <summary>
        ///     Restores the state on a tree that is already visible, for the scroll position to be applied.
        ///     Nodes that no longer exist are ignored; new ones stay closed.
        /// </summary>
        public void ApplyTo(TreeView treeView)
        {
            TreeNode selected = null;
            TreeNode top = null;

            treeView.BeginUpdate();
            treeView.CollapseAll();
            Visit(treeView.Nodes, string.Empty, (node, key) =>
            {
                if (_openNodes.Contains(key))
                {
                    node.Expand();
                }
                if (key == _selectedNode)
                {
                    selected = node;
                }
                if (key == _topNode)
                {
                    top = node;
                }
            });

            // Selecting a node inside a closed branch would open it.
            treeView.SelectedNode = selected != null && IsReachable(selected) ? selected : null;
            treeView.EndUpdate();

            if (top != null && IsReachable(top))
            {
                treeView.TopNode = top;
            }
            else if (treeView.Nodes.Count > 0)
            {
                treeView.TopNode = selected != null && IsReachable(selected) ? selected : treeView.Nodes[0];
            }
        }

        private static bool IsReachable(TreeNode node)
        {
            for (var parent = node.Parent; parent != null; parent = parent.Parent)
            {
                if (!parent.IsExpanded)
                {
                    return false;
                }
            }
            return true;
        }

        private static void Visit(TreeNodeCollection nodes, string parentKey, Action<TreeNode, string> action)
        {
            var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (TreeNode node in nodes)
            {
                var source = ((TextBoundary)node.Tag).Source;
                string deltaKey;
                source.Attributes.TryGetValue(KeyAttribute, out deltaKey);
                var identity = source.TagName + PartSeparator + deltaKey;

                int rank;
                ranks.TryGetValue(identity, out rank);
                ranks[identity] = rank + 1;

                var key = parentKey + LevelSeparator + identity + PartSeparator + rank;
                action(node, key);
                Visit(node.Nodes, key, action);
            }
        }
    }
}
