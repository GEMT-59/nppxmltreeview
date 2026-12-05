using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

using Serilog;

namespace NppXmlTreeviewPlugin.Parsers
{
    /// <summary>
    ///     Represents a Notepadd++ Xml Node.
    /// </summary>
    public class NppXmlNode
    {
        private static int _nodeId = 1;

        /// <summary>
        ///     The start position of the node.
        /// </summary>
        public NppXmlNodePosition StartPosition { get; }

        /// <summary>
        ///     The end position of the node.
        /// </summary>
        public NppXmlNodePosition EndPosition { get; private set; }

        /// <summary>
        ///     The name of the node.
        /// </summary>
        public string Name { get; private set; }

        /// <summary>
        ///     The XML tag name of the node (Name can be replaced by an attribute value).
        /// </summary>
        public string TagName { get; }

        /// <summary>
        ///     The XML attributes of the element.
        /// </summary>
        public IReadOnlyDictionary<string, string> Attributes => _attributes;

        private readonly Dictionary<string, string> _attributes = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        ///     The comment that opens the content of the element, on a single line; null when there is none.
        /// </summary>
        public string Comment { get; private set; }

        /// <summary>
        ///     Internal id for the node.
        /// </summary>
        public int Id { get; }

        /// <summary>
        ///     The childrens of the node.
        /// </summary>
        public IReadOnlyCollection<NppXmlNode> ChildNodes => _childNodes;

        /// <summary>
        ///     The parent of the node.
        /// </summary>
        private NppXmlNode Parent { get; }

        /// <summary>
        ///     Flag to indicate if the node has child nodes.
        /// </summary>
        public bool HasChildNodes => ChildNodes.Any();

        private readonly List<NppXmlNode> _childNodes;

        /// <summary>
        ///     The default constructor for the class.
        /// </summary>
        /// <param name="name">The node name.</param>
        /// <param name="startPosition">The node start position.</param>
        private NppXmlNode(string name, NppXmlNodePosition startPosition)
        {
            Name = name;
            TagName = name;
            StartPosition = startPosition;
            Id = _nodeId;
            _childNodes = new List<NppXmlNode>();

            _nodeId++;
        }

        /// <summary>
        ///     The default constructor for the class.
        /// </summary>
        /// <param name="name">The node name.</param>
        /// <param name="startPosition">The node start position.</param>
        /// <param name="parent">The parent node.</param>
        private NppXmlNode(string name, NppXmlNodePosition startPosition, NppXmlNode parent)
        {
            Name = name;
            TagName = name;
            StartPosition = startPosition;
            Parent = parent;
            Id = _nodeId;
            _childNodes = new List<NppXmlNode>();

            _nodeId++;
        }

        /// <summary>
        ///     Returns the first NppXmlNode for the line number.
        /// </summary>
        /// <param name="lineNumber">The line number.</param>
        /// <param name="positionInLine">The position in line.</param>
        /// <returns>The first NppXmlNode in the line.</returns>
        public NppXmlNode FindNppXmlNodeByLine(int lineNumber, int positionInLine)
        {
            if(StartPosition.LineNumber.Equals(lineNumber)
               && StartPosition.LinePosition <= positionInLine
               && EndPosition.LinePosition >= positionInLine)
                return this;

            if(!HasChildNodes)
                return null;

            foreach(var nppXmlNode in ChildNodes)
            {
                var node = nppXmlNode.FindNppXmlNodeByLine(lineNumber, positionInLine);
                if(null != node)
                    return node;
            }

            return null;
        }

        /// <summary>
        ///     Counts the attribute names used by this node and its descendants.
        /// </summary>
        /// <param name="tagName">Limits the count to the elements with this tag name; null counts all.</param>
        /// <returns>The number of elements carrying each attribute, sorted by attribute name.</returns>
        public SortedDictionary<string, int> CountAttributeNames(string tagName = null)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            CountAttributeNames(tagName, counts);
            return counts;
        }

        private void CountAttributeNames(string tagName, IDictionary<string, int> counts)
        {
            if(tagName == null || TagName == tagName)
            {
                foreach(var name in _attributes.Keys)
                {
                    int count;
                    counts.TryGetValue(name, out count);
                    counts[name] = count + 1;
                }
            }

            foreach(var child in _childNodes)
            {
                child.CountAttributeNames(tagName, counts);
            }
        }

        /// <summary>
        ///     Builds the node label: the name followed by the requested attributes the element has.
        /// </summary>
        /// <param name="attributeNames">The attributes to display, in display order.</param>
        /// <returns>The label.</returns>
        public string GetLabel(IEnumerable<string> attributeNames)
        {
            return string.Concat(GetLabelParts(attributeNames).Select(x => x.Text));
        }

        /// <summary>
        ///     Splits the node label, so that attribute names and values can be told apart.
        /// </summary>
        /// <param name="attributeNames">The attributes to display, in display order.</param>
        /// <returns>The pieces of the label, in display order.</returns>
        public IReadOnlyList<NppXmlLabelPart> GetLabelParts(IEnumerable<string> attributeNames)
        {
            const int maxValueLength = 60;
            var parts = new List<NppXmlLabelPart> { new NppXmlLabelPart(Name) };

            foreach(var attributeName in attributeNames)
            {
                string value;
                if(!_attributes.TryGetValue(attributeName, out value))
                    continue;

                if(value.Length > maxValueLength)
                    value = value.Substring(0, maxValueLength) + "...";

                parts.Add(new NppXmlLabelPart(parts.Count == 1 ? "   [" : " | "));
                parts.Add(new NppXmlLabelPart(attributeName, NppXmlLabelPartKind.AttributeName));
                parts.Add(new NppXmlLabelPart("="));
                parts.Add(new NppXmlLabelPart(value, NppXmlLabelPartKind.AttributeValue));
            }

            if(parts.Count > 1)
                parts.Add(new NppXmlLabelPart("]"));

            if(Comment != null)
            {
                parts.Add(new NppXmlLabelPart("   "));
                parts.Add(new NppXmlLabelPart(Comment, NppXmlLabelPartKind.Comment));
            }

            return parts;
        }

        /// <summary>
        ///     Counts the elements below this node, grouped by tag name.
        /// </summary>
        /// <returns>The number of elements for each tag name, sorted by tag name.</returns>
        public SortedDictionary<string, int> CountDescendantTagNames()
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            CountDescendantTagNames(counts);
            return counts;
        }

        private void CountDescendantTagNames(IDictionary<string, int> counts)
        {
            foreach(var child in _childNodes)
            {
                int count;
                counts.TryGetValue(child.TagName, out count);
                counts[child.TagName] = count + 1;
                child.CountDescendantTagNames(counts);
            }
        }

        /// <summary>
        ///     Method to try parse the XML.
        /// </summary>
        /// <param name="xml">The XMl as string.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="nppXmlNode">The Notepad++ XmlNode.</param>
        /// <returns>True if parse successfully, false otherwise.</returns>
        public static bool TryParse(string xml, ILogger logger, out NppXmlNode nppXmlNode)
        {
            return TryParse(xml, null, logger, out nppXmlNode);
        }

        /// <summary>
        ///     Method to try parse the XML.
        /// </summary>
        /// <param name="xml">The XMl as string.</param>
        /// <param name="nodeNameAttribute">
        ///     The attribute, that will be used as node name. If no one of that attribute, tag name
        ///     will be used
        /// </param>
        /// <param name="logger">The logger.</param>
        /// <param name="nppXmlNode">The Notepad++ XmlNode.</param>
        /// <returns>True if parse successfully, false otherwise.</returns>
        public static bool TryParse(string xml, string nodeNameAttribute, ILogger logger, out NppXmlNode nppXmlNode)
        {
            nppXmlNode = null;
            _nodeId = 1;

            try
            {
                using(var stringReader = new StringReader(xml))
                {
                    using(var xmlTextReader = new XmlTextReader(stringReader))
                    {
                        while(xmlTextReader.Read())
                        {
                            if(xmlTextReader.NodeType != XmlNodeType.Element || !xmlTextReader.IsStartElement())
                                continue;

                            nppXmlNode = new NppXmlNode(xmlTextReader.Name, new NppXmlNodePosition(xmlTextReader));

                            ReadChildOrSibling(xmlTextReader, xmlTextReader.Depth, nppXmlNode, nodeNameAttribute);
                        }

                        if(null == nppXmlNode)
                            throw new ArgumentException("nppXmlNode");

                        nppXmlNode.EndPosition = new NppXmlNodePosition(xmlTextReader, true);

                        return true;
                    }
                }
            }
            catch(Exception exception)
            {
                logger.Warning(exception, exception.Message);
                nppXmlNode = null;
                return false;
            }
        }

        /// <summary>
        ///     Method to read a child or a sibling of the node.
        /// </summary>
        /// <param name="xmlTextReader">The XML text reader.</param>
        /// <param name="currentDepth">The current depth on the XML tree.</param>
        /// <param name="node">The XML node.</param>
        /// <param name="nodeNameAttribute">The node attribute name.</param>
        private static void ReadChildOrSibling(XmlTextReader xmlTextReader,
                                               int currentDepth,
                                               NppXmlNode node,
                                               string nodeNameAttribute)
        {
            var nodeName = xmlTextReader.Name;
            if(!string.IsNullOrEmpty(nodeNameAttribute))
            {
                var attr = xmlTextReader.GetAttribute(nodeNameAttribute);
                if(attr != null)
                    nodeName = attr;
            }

            node.Name = nodeName;

            // True until something else than white space or a comment is read inside the element.
            var atContentStart = !xmlTextReader.IsEmptyElement;

            // The reader is still on the element: keep its attributes.
            if(xmlTextReader.MoveToFirstAttribute())
            {
                do
                {
                    node._attributes[xmlTextReader.Name] = xmlTextReader.Value;
                }
                while(xmlTextReader.MoveToNextAttribute());

                xmlTextReader.MoveToElement();
            }

            while(xmlTextReader.Read())
            {
                if(atContentStart
                   && xmlTextReader.NodeType != XmlNodeType.Whitespace
                   && xmlTextReader.NodeType != XmlNodeType.SignificantWhitespace)
                {
                    // Only the first comment is kept.
                    if(xmlTextReader.NodeType == XmlNodeType.Comment)
                        node.Comment = ToSingleLine(xmlTextReader.Value);

                    atContentStart = false;
                }

                // It's a sibling.
                if(currentDepth == xmlTextReader.Depth)
                {
                    if(xmlTextReader.NodeType != XmlNodeType.Element || !xmlTextReader.IsStartElement())
                        return;

                    var sibling = new NppXmlNode(xmlTextReader.Name,
                        new NppXmlNodePosition(xmlTextReader),
                        node.Parent);
                    node.Parent.AddNode(sibling);

                    // Can be a single node.
                    sibling.EndPosition = new NppXmlNodePosition(xmlTextReader, true);

                    ReadChildOrSibling(xmlTextReader, xmlTextReader.Depth, sibling, nodeNameAttribute);

                    sibling.EndPosition = new NppXmlNodePosition(xmlTextReader, true);

                    return;
                }

                if(xmlTextReader.NodeType != XmlNodeType.Element || !xmlTextReader.IsStartElement())
                    continue;

                // It's a child.
                var child = new NppXmlNode(xmlTextReader.Name, new NppXmlNodePosition(xmlTextReader), node);
                node.AddNode(child);

                // Can be a single node.
                child.EndPosition = new NppXmlNodePosition(xmlTextReader, true);

                ReadChildOrSibling(xmlTextReader, xmlTextReader.Depth, child, nodeNameAttribute);

                child.EndPosition = new NppXmlNodePosition(xmlTextReader, true);
            }
        }

        /// <summary>
        ///     Makes a comment fit in a node label; null when nothing is left.
        /// </summary>
        private static string ToSingleLine(string comment)
        {
            const int maxLength = 100;
            var text = string.Join(" ", comment.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

            if(text.Length > maxLength)
                text = text.Substring(0, maxLength) + "...";

            return text.Length == 0 ? null : text;
        }

        private void AddNode(NppXmlNode node)
        {
            _childNodes.Add(node);
        }
    }
}