using UnityEngine;

/// <summary>
/// Draws the map's terrain trees at more detail than their distance alone gives them. From the whole-kingdom view
/// (about 900 m away) every Synty tree dropped to its last LOD, a few pale crossed cards, and the smaller trees and
/// bushes weren't drawn at all, so the forests read as scattered lime stars. At 3 the trees show a middle LOD with
/// solid canopies; 6 and 12 looked the same from the map camera.
/// </summary>
/// <remarks>
/// Set every frame because Unity doesn't save <see cref="Terrain.treeLODBiasMultiplier"/>: loading the scene, editing
/// trees or a terrain rebuild put it back to 1. Only this scene's terrains, so the battle's fields keep theirs.
/// </remarks>
[ExecuteAlways]
public class MapTreeDetail : MonoBehaviour
{
    [Tooltip("Multiplies the LOD bias for this scene's terrain trees. 1 is Unity's own choice.")]
    [SerializeField, Min(0.1f)] float treeLodBias = 3f;

    void Update()
    {
        foreach (var terrain in Terrain.activeTerrains)
            if (terrain != null && terrain.gameObject.scene == gameObject.scene && terrain.treeLODBiasMultiplier != treeLodBias)
                terrain.treeLODBiasMultiplier = treeLodBias;
    }
}
