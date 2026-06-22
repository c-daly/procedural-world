using UnityEngine;

namespace ProceduralWorld.Life
{
    // The primitive Sphere mesh is a unit-diameter sphere (bounds [-0.5,+0.5]^3) -- the SAME unit box as
    // the primitive Cube. So scaling it by a part's existing localScale yields the ellipsoid inscribed in
    // exactly the box the cube filled (same centre/extents/orientation): no mass/drag/transform change.
    static class CreatureMeshes
    {
        static Mesh _unitSphere;
        public static Mesh UnitSphere
        {
            get
            {
                if (_unitSphere == null)
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    _unitSphere = tmp.GetComponent<MeshFilter>().sharedMesh;   // shared built-in; never Destroy the mesh
                    if (Application.isPlaying) Object.Destroy(tmp); else Object.DestroyImmediate(tmp);
                }
                return _unitSphere;
            }
        }

        // Bare render part: GameObject + MeshFilter(shared sphere) + MeshRenderer. NO collider
        // (CreatePrimitive would add one). Caller sets transform + localScale + material.
        public static GameObject MakeSphereGO(string name)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = UnitSphere;
            go.AddComponent<MeshRenderer>();
            return go;
        }
    }
}
