namespace NppXmlTreeviewPlugin.Parsers
{
    /// <summary>
    ///     What a piece of a node label stands for.
    /// </summary>
    public enum NppXmlLabelPartKind
    {
        Text,
        AttributeName,
        AttributeValue,
        Comment
    }

    /// <summary>
    ///     A piece of a node label.
    /// </summary>
    public class NppXmlLabelPart
    {
        public NppXmlLabelPart(string text, NppXmlLabelPartKind kind = NppXmlLabelPartKind.Text)
        {
            Text = text;
            Kind = kind;
        }

        public string Text { get; }

        public NppXmlLabelPartKind Kind { get; }
    }
}
