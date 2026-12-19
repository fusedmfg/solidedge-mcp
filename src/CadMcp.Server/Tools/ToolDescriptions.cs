namespace CadMcp.Server.Tools;

internal static class ToolDescriptions
{
    public const string BuiltInPlanes =
        "TopXY (normal +Z, sketch X=+X, Y=+Y), FrontXZ (normal -Y, sketch X=+X, Y=+Z), RightYZ (normal +X, sketch X=+Y, Y=+Z)";

    public const string PlaneWithDatumAndFace =
        $"Reference plane: {BuiltInPlanes}, Datum:<name-or-index>, or Face:<1-based-index>.";

    public const string PlaneWithDatum =
        $"Reference plane: {BuiltInPlanes}, or Datum:<name-or-index>.";
}
