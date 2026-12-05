using System;
using System.Collections.Generic;
using System.Linq;
using NppXmlTreeviewPlugin.Parsers;

namespace NppXmlTreeviewPlugin
{
    /// <summary>
    ///     The attributes displayed for one type of XML document, identified by its root tag name:
    ///     a common list, which an element name can replace with its own list.
    ///     Never modified in place, because the background worker reads it.
    /// </summary>
    class AttributeProfile
    {
        private const string CommonKey = "*";

        private readonly Dictionary<string, string[]> _byTag;

        public string DocumentType { get; }

        public string[] Common { get; }

        public IEnumerable<string> CustomizedTags => _byTag.Keys.OrderBy(x => x, StringComparer.Ordinal);

        private string Section => "Attributes:" + DocumentType;

        private AttributeProfile(string documentType, string[] common, Dictionary<string, string[]> byTag)
        {
            DocumentType = documentType;
            Common = common;
            _byTag = byTag;
        }

        /// <summary>
        ///     Reads the settings that apply to a parsed document.
        /// </summary>
        public static AttributeProfile Load(NppXmlNode root)
        {
            var section = "Attributes:" + root.TagName;
            // A type of document never configured starts from the former single list.
            var common = Main.LoadAttributeList(section, CommonKey) ?? Main.LoadShownAttributes();
            var byTag = new Dictionary<string, string[]>(StringComparer.Ordinal);

            foreach (var tag in new[] { root.TagName }.Concat(root.CountDescendantTagNames().Keys))
            {
                var list = Main.LoadAttributeList(section, tag);
                if (list != null)
                {
                    byTag[tag] = list;
                }
            }

            return new AttributeProfile(root.TagName, common, byTag);
        }

        public bool IsCustomized(string tag) => _byTag.ContainsKey(tag);

        /// <summary>
        ///     The attributes to display on the elements with this tag name.
        /// </summary>
        public string[] For(string tag)
        {
            string[] list;
            return _byTag.TryGetValue(tag, out list) ? list : Common;
        }

        /// <summary>
        ///     Saves a new common list.
        /// </summary>
        public AttributeProfile WithCommon(string[] attributes)
        {
            Main.SaveAttributeList(Section, CommonKey, attributes);
            return new AttributeProfile(DocumentType, attributes, _byTag);
        }

        /// <summary>
        ///     Saves the list of an element name; null goes back to the common list.
        /// </summary>
        public AttributeProfile WithTag(string tag, string[] attributes)
        {
            Main.SaveAttributeList(Section, tag, attributes);

            var byTag = new Dictionary<string, string[]>(_byTag, StringComparer.Ordinal);
            if (attributes == null)
            {
                byTag.Remove(tag);
            }
            else
            {
                byTag[tag] = attributes;
            }
            return new AttributeProfile(DocumentType, Common, byTag);
        }
    }
}
