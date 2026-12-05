using System.Drawing;
using System.Windows.Forms;
using NppXmlTreeviewPlugin.Parsers;

namespace NppXmlTreeviewPlugin.Forms
{
    /// <summary>
    ///     Draws the node labels of a tree view with their own colours for attribute names, values and comments.
    ///     The rest of the label, and the tree itself, keep the colour of the tree view.
    /// </summary>
    class LabelPainter
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                                              TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

        // The margin the tree view itself leaves before a label.
        private const int LeftMargin = 2;

        private readonly TreeView _treeView;

        public Color NameColor { get; set; }

        public Color ValueColor { get; set; }

        public Color CommentColor { get; set; }

        public LabelPainter(TreeView treeView)
        {
            _treeView = treeView;
            treeView.DrawMode = TreeViewDrawMode.OwnerDrawText;
            treeView.DrawNode += DrawNode;
        }

        private void DrawNode(object sender, DrawTreeNodeEventArgs e)
        {
            // The tree view also raises the event, without bounds, for rows that are not displayed.
            if (e.Bounds.Width == 0 || e.Bounds.Height == 0)
            {
                return;
            }

            if (!(e.Node.Tag is TextBoundary) || ((TextBoundary)e.Node.Tag).LabelParts == null)
            {
                e.DrawDefault = true;
                return;
            }

            // As in the default drawing, the selection is only shown while the tree has the focus.
            var selected = (e.State & TreeNodeStates.Selected) != 0 && _treeView.Focused;
            var font = e.Node.NodeFont ?? _treeView.Font;

            using (var background = new SolidBrush(selected ? SystemColors.Highlight : _treeView.BackColor))
            {
                e.Graphics.FillRectangle(background, e.Bounds);
            }

            var x = e.Bounds.X + LeftMargin;
            foreach (var part in ((TextBoundary)e.Node.Tag).LabelParts)
            {
                // One colour on the selection, so that it stays readable.
                var color = selected ? SystemColors.HighlightText : ColorOf(part.Kind);
                var width = TextRenderer.MeasureText(e.Graphics, part.Text, font,
                    new Size(int.MaxValue, e.Bounds.Height), Flags).Width;

                TextRenderer.DrawText(e.Graphics, part.Text, font,
                    new Rectangle(x, e.Bounds.Y, width, e.Bounds.Height), color, Flags);
                x += width;
            }
        }

        private Color ColorOf(NppXmlLabelPartKind kind)
        {
            switch (kind)
            {
                case NppXmlLabelPartKind.AttributeName:
                    return NameColor;
                case NppXmlLabelPartKind.AttributeValue:
                    return ValueColor;
                case NppXmlLabelPartKind.Comment:
                    return CommentColor;
                default:
                    return _treeView.ForeColor;
            }
        }
    }
}
