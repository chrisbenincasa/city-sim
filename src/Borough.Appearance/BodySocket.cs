using System.Numerics;

namespace Borough.Appearance;

/// <summary>Typed near-band architectural detail sockets emitted by <see cref="FamilyBodyBuilder"/>.</summary>
public enum BodySocketKind : byte
{
    RoofHvac,
    RoofPlantScreen,
    RoofWaterTank,
    RoofSkylight,
    RoofSolarBank,
    RoofPergola,
    EntryCanopyModern,
    EntryPortico,
    ShopAwning,
    BladeSign,
    WindowBox,
    CivicCupola,
    HospitalHelipad,
    PodiumTree,
    PorchGable,
    PorchVeranda,
    PorchModernBox,
    StoopSteps,
    DormerGable,
    DormerShed,
    ChimneyBrickStack,
    ChimneyModernFlue,
    BayWindowCanted,
    BayWindowBox,
    BalconyJuliet,
    BalconyCantilever,
}

/// <summary>
/// A near-band attachment point on a generated body in Godot Y-up local coordinates (+X right,
/// +Y up, +Z toward the street). Dressed by shared MultiMesh layers in <c>Main.FamilySockets</c>.
/// </summary>
/// <param name="Kind">Which detail kit module family this socket accepts.</param>
/// <param name="LocalPos">Attachment point relative to the body's origin, in metres.</param>
/// <param name="Yaw">Rotation about +Y in radians; 0 faces the street (+Z).</param>
/// <param name="Span">Available width along the attachment surface, in metres.</param>
/// <param name="Seed">Deterministic local seed for per-socket variation and tinting.</param>
/// <param name="UnitIndex">Associated ground-floor commercial unit index, or -1 for building-wide sockets.</param>
public readonly record struct BodySocket(
    BodySocketKind Kind,
    Vector3 LocalPos,
    float Yaw,
    float Span,
    uint Seed,
    int UnitIndex = -1);
