namespace Relatude.DB.Datamodels.Properties;
/// <summary>
/// The control an editing interface gives a string array property. Presentation only: the values are stored the same.
/// </summary>
public enum StringArrayControlType {
    /// <summary>The values as tags in one line, each removed by its own button and added by typing.</summary>
    TagList,
    /// <summary>The values as a list, one under the other, each opened in a dialog to be edited, several lines if need be.</summary>
    ListBox,
    /// <summary>The values as lines of text, one value a line.</summary>
    TextField,
}
