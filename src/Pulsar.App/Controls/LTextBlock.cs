using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Pulsar.Core.Localization;

namespace Pulsar.App.Controls;

/// <summary>
/// TextBlock qui traduit son texte au moment où il est affecté (littéral XAML, liaison ou code).
/// En français, aucune transformation. Sert à toute l'interface pour que la langue se change en un seul endroit.
/// </summary>
public class LTextBlock : TextBlock
{
    static LTextBlock()
    {
        var b = (FrameworkPropertyMetadata)TextProperty.GetMetadata(typeof(TextBlock));
        var flags = FrameworkPropertyMetadataOptions.None;
        if (b.AffectsMeasure) flags |= FrameworkPropertyMetadataOptions.AffectsMeasure;
        if (b.AffectsArrange) flags |= FrameworkPropertyMetadataOptions.AffectsArrange;
        if (b.AffectsParentMeasure) flags |= FrameworkPropertyMetadataOptions.AffectsParentMeasure;
        if (b.AffectsRender) flags |= FrameworkPropertyMetadataOptions.AffectsRender;
        if (b.BindsTwoWayByDefault) flags |= FrameworkPropertyMetadataOptions.BindsTwoWayByDefault;
        TextProperty.OverrideMetadata(typeof(LTextBlock),
            new FrameworkPropertyMetadata(b.DefaultValue, flags, null, Coerce));
    }

    internal static object Coerce(DependencyObject d, object value) =>
        value is string s && Loc.IsEnglish ? Loc.T(s) : value;
}

/// <summary>Run traduisant son texte (même principe que <see cref="LTextBlock"/>).</summary>
public class LRun : Run
{
    static LRun()
    {
        var b = (FrameworkPropertyMetadata)TextProperty.GetMetadata(typeof(Run));
        var flags = FrameworkPropertyMetadataOptions.None;
        if (b.AffectsMeasure) flags |= FrameworkPropertyMetadataOptions.AffectsMeasure;
        if (b.AffectsRender) flags |= FrameworkPropertyMetadataOptions.AffectsRender;
        if (b.BindsTwoWayByDefault) flags |= FrameworkPropertyMetadataOptions.BindsTwoWayByDefault;
        TextProperty.OverrideMetadata(typeof(LRun),
            new FrameworkPropertyMetadata(b.DefaultValue, flags, null, LTextBlock.Coerce));
    }
}
