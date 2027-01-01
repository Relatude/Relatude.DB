using System.Text.RegularExpressions;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>What people call the parts of a datamodel: the title given to one, else its code name as words.</summary>
public static partial class ModelNames {
    public static string Of(NodeTypeModel type) => type.Title is { Length: > 0 } title ? title : Words(type.CodeName);
    public static string Of(PropertyModel property) => property.Title is { Length: > 0 } title ? title : Words(property.CodeName);
    /// <summary>A code name as words: "IntroText" is "Intro Text", an interface's "ITextBlock" "Text Block".</summary>
    public static string Words(string codeName) =>
        betweenWords().Replace(codeName.Length > 1 && codeName[0] == 'I' && char.IsUpper(codeName[1]) ? codeName[1..] : codeName, " ");
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex betweenWords();
}
