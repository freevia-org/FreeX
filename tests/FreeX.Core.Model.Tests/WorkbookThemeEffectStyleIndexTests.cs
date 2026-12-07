using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class WorkbookThemeEffectStyleIndexTests
{
    // Shape of the Office 2013+ theme: the first two effect styles are empty and only the third
    // carries an outer shadow. Shapes with effectRef idx 1 or 2 must draw no theme effect.
    private const string Office2013EffectStyles = """
        <a:fmtScheme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Office">
          <a:fillStyleLst/>
          <a:lnStyleLst/>
          <a:effectStyleLst>
            <a:effectStyle><a:effectLst/></a:effectStyle>
            <a:effectStyle><a:effectLst/></a:effectStyle>
            <a:effectStyle>
              <a:effectLst>
                <a:outerShdw blurRad="57150" dist="19050" dir="5400000" algn="ctr" rotWithShape="0">
                  <a:srgbClr val="000000"><a:alpha val="63000"/></a:srgbClr>
                </a:outerShdw>
              </a:effectLst>
            </a:effectStyle>
          </a:effectStyleLst>
          <a:bgFillStyleLst/>
        </a:fmtScheme>
        """;

    private const string ReflectionAndBevelStyles = """
        <a:fmtScheme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Custom">
          <a:fillStyleLst/>
          <a:lnStyleLst/>
          <a:effectStyleLst>
            <a:effectStyle>
              <a:effectLst>
                <a:reflection blurRad="6350" stA="52000" endA="300" endPos="35000" dist="38100" dir="5400000" sy="-100000" algn="bl" rotWithShape="0"/>
              </a:effectLst>
            </a:effectStyle>
            <a:effectStyle>
              <a:effectLst/>
              <a:scene3d><a:camera prst="orthographicFront"/><a:lightRig rig="threePt" dir="t"/></a:scene3d>
              <a:sp3d><a:bevelT w="63500" h="25400"/></a:sp3d>
            </a:effectStyle>
          </a:effectStyleLst>
          <a:bgFillStyleLst/>
        </a:fmtScheme>
        """;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void GetEffectStyle_EmptyOfficeStyles_DrawNothing(int index)
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);

        theme.GetEffectStyle(index).Should().BeNull();
        theme.ResolveShapeEffectStyle(usesThemeEffects: true, index).Should().BeNull();
    }

    [Fact]
    public void GetEffectStyle_ThirdOfficeStyle_IsTheOuterShadow()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);

        var style = theme.GetEffectStyle(3);

        style.Should().NotBeNull();
        style!.HasShadow.Should().BeTrue();
        style.ShadowOpacity.Should().BeApproximately(0.63, 0.0001);
        style.ShadowOffsetY.Should().Be(2);
    }

    [Fact]
    public void GetEffectStyle_IndexZeroOrUnused_DrawsNothing()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);

        theme.GetEffectStyle(0).Should().BeNull();
        theme.ResolveShapeEffectStyle(usesThemeEffects: false, 3).Should().BeNull();
    }

    [Fact]
    public void ResolveShapeEffectStyle_UnknownIndex_KeepsFirstNonEmptyStyle()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);

        theme.ResolveShapeEffectStyle(usesThemeEffects: true, 0).Should().Be(theme.EffectDefaults);
        theme.EffectDefaults!.HasShadow.Should().BeTrue();
    }

    [Fact]
    public void GetEffectStyle_IndexPastList_ClampsToLastStyle()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);

        theme.GetEffectStyle(7).Should().Be(theme.GetEffectStyle(3));
    }

    [Fact]
    public void GetEffectStyle_ReadsReflectionValues()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(ReflectionAndBevelStyles);

        var reflection = theme.GetEffectStyle(1);

        reflection.Should().NotBeNull();
        reflection!.HasReflection.Should().BeTrue();
        reflection.ReflectionStartOpacity.Should().BeApproximately(0.52, 0.0001);
        reflection.ReflectionEndOpacity.Should().BeApproximately(0.003, 0.0001);
        reflection.ReflectionEndPosition.Should().BeApproximately(0.35, 0.0001);
        reflection.ReflectionDistance.Should().BeApproximately(4, 0.0001);
        reflection.HasBevel.Should().BeFalse();

        var bevel = theme.GetEffectStyle(2);
        bevel!.HasBevel.Should().BeTrue();
        bevel.HasThreeDRotation.Should().BeTrue();
        bevel.HasReflection.Should().BeFalse();
    }

    [Fact]
    public void GetEffectStyle_ThemeWithoutNativeXml_UsesThemeWideDefaults()
    {
        var defaults = new WorkbookThemeEffectDefaults(ShadowOpacity: 0.3, ShadowOffsetX: 2, ShadowOffsetY: 2);
        var theme = WorkbookTheme.Office with { NativeFormatSchemeXml = null, EffectDefaults = defaults };

        theme.GetEffectStyle(2).Should().Be(defaults);
    }

    [Fact]
    public void ResolveThemeEffectStyle_AuthoredEffectListReplacesThemeEffectList()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(Office2013EffectStyles);
        var shape = new DrawingShapeModel
        {
            UsesThemeEffects = true,
            ThemeEffectStyleIndex = 3,
            EffectPreset = DrawingShapeEffectPreset.Glow,
        };

        shape.ResolveThemeEffectStyle(theme).Should().BeNull("an explicit effectLst replaces the style's shadow");

        shape.EffectPreset = DrawingShapeEffectPreset.Bevel;
        shape.ResolveThemeEffectStyle(theme)!.HasShadow.Should().BeTrue("sp3d does not touch the effect list");
    }

    [Fact]
    public void ResolveThemeEffectStyle_AuthoredBevelReplacesThemeBevelOnly()
    {
        var theme = WorkbookTheme.Office.WithNativeFormatSchemeXml(ReflectionAndBevelStyles);
        var shape = new DrawingShapeModel
        {
            UsesThemeEffects = true,
            ThemeEffectStyleIndex = 2,
            EffectPreset = DrawingShapeEffectPreset.Bevel,
        };

        var style = shape.ResolveThemeEffectStyle(theme);

        style!.HasBevel.Should().BeFalse();
        style.HasThreeDRotation.Should().BeTrue();
    }
}
