namespace PoBox.Audio
{
    /// <summary>
    /// What a contact struck, for the modal impact sound (<see cref="ImpactModalSettings"/>, 2026-11-25). The places
    /// after Canvas (2026-12-09) are where on the head, the trunk or the guard a punch landed (<see cref="ContactZones"/>):
    /// each sounds its own. Appended, never reordered: the int is what a <see cref="SurfaceMaterial"/> asset stores.
    /// </summary>
    public enum ContactKind { Head, Torso, GloveOnGlove, Canvas, Jaw, Nose, Temple, Liver, Arm }
}
