using UnityEditor;

// The snow surface picture (Resources/Thaw/SnowSurface.png) holds directions and heights, not colours, so it must be
// imported without the colour conversion. This sets that by itself whenever the file is imported.
class ThawTextureImport : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if (!assetPath.EndsWith("Resources/Thaw/SnowSurface.png")) return;
        var t = (TextureImporter)assetImporter;
        t.textureType = TextureImporterType.Default;
        t.sRGBTexture = false;
        t.mipmapEnabled = true;
        t.anisoLevel = 4;
        t.maxTextureSize = 512;
        t.wrapMode = UnityEngine.TextureWrapMode.Repeat;
    }
}
