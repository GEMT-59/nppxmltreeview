using NppXmlTreeviewPlugin.Parsers;

namespace NppXmlTreeviewPlugin
{
    /// <summary>
    /// Struct to store the text boundary for the treenode.
    /// </summary>
    public struct TextBoundary
    {
        /// <summary>
        /// Default struct constructor.
        /// </summary>
        /// <param name="startNodePosition">The start node position.</param>
        /// <param name="endNodePosition">The end index.</param>
        /// <param name="id">The node id.</param>
        /// <param name="tagName">The XML tag name.</param>
        public TextBoundary(NppXmlNodePosition startNodePosition, NppXmlNodePosition endNodePosition, int id, string tagName)
            : this()
        {
            this.TagName = tagName;
            this.StartNodePosition = startNodePosition;
            this.EndNodePosition = endNodePosition;
            this.Id = id;
        }

        /// <summary>
        /// The start node position of the text.
        /// </summary>
        public NppXmlNodePosition StartNodePosition { get; private set; }

        /// <summary>
        /// The end node position of the text.
        /// </summary>
        public NppXmlNodePosition EndNodePosition { get; private set; }

        /// <summary>
        /// The parsed XML node behind the tree node.
        /// </summary>
        public NppXmlNode Source { get; set; }

        /// <summary>
        /// The pieces of the node label, as currently displayed.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<NppXmlLabelPart> LabelParts { get; set; }

        /// <summary>
        /// The XML tag name.
        /// </summary>
        public string TagName { get; private set; }

        /// <summary>
        /// The node id.
        /// </summary>
        public int Id { get; private set; }
    }
}
