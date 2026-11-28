using System.Windows.Markup;

namespace SpokaPrint.App.Localization;

/// <summary>
/// Texte traduit dans un modèle de données (DataTemplate) : <c>Text="{l:Tr 'Page de test'}"</c>. Les éléments créés
/// par un modèle ne font pas partie de l'arbre logique parcouru par <see cref="Loc.Translate"/> : ils sont traduits
/// ici, à leur création.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }
    public TrExtension(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);
}
