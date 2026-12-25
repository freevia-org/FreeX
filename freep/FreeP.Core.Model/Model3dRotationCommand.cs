using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Free.Shared.Drawing;

namespace FreeP.Core.Model;

/// <summary>Native model transform Euler angles in DrawingML units (60000 per degree).</summary>
public readonly record struct Model3dRotation(int X, int Y, int Z)
{
    public const int UnitsPerDegree = 60000;
    public const int MaxAngle = 360 * UnitsPerDegree;
    public bool IsValid => X >= -MaxAngle && X <= MaxAngle
        && Y >= -MaxAngle && Y <= MaxAngle && Z >= -MaxAngle && Z <= MaxAngle;
}

/// <summary>Edits only the model transform, not the 2D frame or embedded mesh.</summary>
public sealed class SetModel3dRotationCommand : IPresentationCommand
{
    private static readonly XNamespace ModelNs = "http://schemas.microsoft.com/office/drawing/2017/model3d";
    private readonly int _slideIndex;
    private readonly uint _shapeId;
    private readonly Model3dRotation _rotation;
    private string? _oldXml;

    public SetModel3dRotationCommand(int slideIndex, uint shapeId, Model3dRotation rotation)
    {
        if (!rotation.IsValid)
            throw new ArgumentOutOfRangeException(nameof(rotation));
        _slideIndex = slideIndex;
        _shapeId = shapeId;
        _rotation = rotation;
    }

    public string Label => "Rotate 3D Model";

    public static bool TryRead(SlideShape shape, out Model3dRotation rotation)
    {
        rotation = default;
        if (shape.Kind != SlideShapeKind.Model3d || shape.PreservedObject is not
            { ObjectKind: PreservedObjectKind.Model3d } info
            || !TryGetTransform(info.RawXml, out _, out var transform))
            return false;
        var rotations = transform.Elements(ModelNs + "rot").ToList();
        if (rotations.Count > 1)
            return false;
        var element = rotations.SingleOrDefault();
        if (!TryAngle(element?.Attribute("ax"), out var x)
            || !TryAngle(element?.Attribute("ay"), out var y)
            || !TryAngle(element?.Attribute("az"), out var z))
            return false;
        rotation = new(x, y, z);
        return rotation.IsValid;
    }

    public bool HasEffect(Presentation p) =>
        Find(p) is { } shape && TryRead(shape, out var current) && current != _rotation;

    public void Apply(Presentation p)
    {
        if (Find(p) is not { } shape || !TryRead(shape, out _)
            || shape.PreservedObject is not { } info
            || !TryGetTransform(info.RawXml, out var document, out var transform))
            return;
        _oldXml = info.RawXml;
        var rot = transform.Element(ModelNs + "rot");
        if (rot is null)
        {
            rot = new XElement(ModelNs + "rot");
            var next = transform.Elements().FirstOrDefault(e =>
                e.Name == ModelNs + "postTrans" || e.Name.LocalName == "extLst");
            if (next is null) transform.Add(rot);
            else next.AddBeforeSelf(rot);
        }
        rot.SetAttributeValue("ax", _rotation.X);
        rot.SetAttributeValue("ay", _rotation.Y);
        rot.SetAttributeValue("az", _rotation.Z);
        info.RawXml = document.ToString(SaveOptions.DisableFormatting);
    }

    public void Revert(Presentation p)
    {
        if (_oldXml is not null && Find(p)?.PreservedObject is { } info)
            info.RawXml = _oldXml;
    }

    private SlideShape? Find(Presentation p) => _slideIndex >= 0 && _slideIndex < p.Slides.Count
        ? SlideShapeTraversal.FindById(p.Slides[_slideIndex], _shapeId) : null;

    private static bool TryAngle(XAttribute? attribute, out int value)
    {
        value = 0;
        return attribute is null || int.TryParse(attribute.Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetTransform(string xml, out XDocument document, out XElement transform)
    {
        document = null!;
        transform = null!;
        if (string.IsNullOrWhiteSpace(xml))
            return false;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            var models = document.Descendants(ModelNs + "model3d").ToList();
            if (models.Count != 1)
                return false;
            var transforms = models[0].Elements(ModelNs + "trans").ToList();
            if (transforms.Count != 1 || transforms[0].Elements(ModelNs + "rot").Count() > 1)
                return false;
            transform = transforms[0];
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
