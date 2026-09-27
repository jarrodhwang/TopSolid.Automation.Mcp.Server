namespace TopSolid.Automation.Mcp.Contracts
{
    /// <summary>Display-only precision and bounded transport; never document/operation modeling tolerances.</summary>
    public static class GraphicPreviewQuality
    {
        public const double LinearToleranceMm = 0.05;
        public const double AngularToleranceDegrees = 5;
        public const int MaximumTriangles = 2000000;
        public const int MaximumStlBytes = 84 + MaximumTriangles * 50;
        // File-backed previews are streamed from disk/GPU. Keep the hard format
        // guard for in-memory/inline compatibility. File-backed previews use the
        // GLB uint32 format limit and resident-memory budgets protect decoding and
        // rendering below that limit.
        public const int MaximumGlbBytes = 512 * 1024 * 1024;
        public const long MaximumGlbFileBytes = uint.MaxValue;
        // TopSolid CAM exports contain a node for each native tool/operation
        // representation and can legitimately exceed the ordinary CAD preview
        // hierarchy size. Keep the metadata bounded without rejecting a real
        // CAM document before its geometry/triangle limits are evaluated.
        public const int MaximumPreviewNodes = 16384;
        public const int MaximumPreviewMeshes = 4096;
        // CAM context includes machine, stock and operation representations in
        // one scene. Keep its larger GPU-backed budget separate from ordinary CAD.
        public const int MaximumCamTriangles = 8000000;
        public const int ChunkBytes = 512 * 1024;
        // Large geometry is streamed in bounded chunks, never a single enormous JSON line.
        public const int MaximumRpcLineCharacters = (84 + 250000 * 50 + 2) / 3 * 4 + 65536;
    }
}
