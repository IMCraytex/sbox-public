using HalfEdgeMesh;

namespace Editor.MeshEditor;

partial class FaceTool
{
	/// <summary>
	/// Distance (in world units) each edge of a face moves inward when insetting.
	/// </summary>
	[Range( 0.5f, 256f, slider: false ), Step( 0.5f ), Title( "Inset Amount" )]
	public float InsetAmount { get; set; } = 8.0f;

	/// <summary>
	/// Insets each selected face: creates a smaller face inside it, ringed by border quads, by mitering the
	/// boundary inward by <see cref="InsetAmount"/>. Built on ExtrudeFaces(0) + per-vertex offset, so it's addon-side.
	/// </summary>
	public void InsetFaces()
	{
		var faces = Selection.OfType<MeshFace>().Where( f => f.IsValid() ).ToArray();
		if ( faces.Length == 0 )
			return;

		var components = faces.Select( f => f.Component ).Distinct().ToArray();

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( "Inset Faces" )
			.WithComponentChanges( components )
			.Push() )
		{
			Selection.Clear();

			foreach ( var group in faces.GroupBy( f => f.Component ) )
			{
				var mesh = group.Key.Mesh;

				foreach ( var face in group )
				{
					if ( !face.IsValid() )
						continue;

					mesh.ExtrudeFaces( [face.Handle], out var newFaces, out _, Vector3.Zero );

					foreach ( var inner in newFaces )
					{
						InsetFaceLoop( mesh, inner, InsetAmount );
						Selection.Add( new MeshFace( group.Key, inner ) );
					}
				}

				mesh.ComputeFaceTextureCoordinatesFromParameters();
			}
		}
	}

	/// <summary>
	/// Moves a face's boundary vertices inward along their angle bisectors so each edge offsets by a constant distance.
	/// </summary>
	private static void InsetFaceLoop( PolygonMesh mesh, FaceHandle face, float amount )
	{
		mesh.GetVerticesConnectedToFace( face, out var verts );
		var n = verts.Length;
		if ( n < 3 )
			return;

		mesh.ComputeFaceNormal( face, out var normal );

		var pos = new Vector3[n];
		for ( int i = 0; i < n; i++ )
			pos[i] = mesh.GetVertexPosition( verts[i] );

		var newPos = new Vector3[n];
		for ( int i = 0; i < n; i++ )
		{
			var prev = pos[(i - 1 + n) % n];
			var cur = pos[i];
			var next = pos[(i + 1) % n];

			// Inward normals of the two edges meeting at this vertex (CCW face => N x edgeDir points inward).
			var inPrev = normal.Cross( (cur - prev).Normal ).Normal;
			var inNext = normal.Cross( (next - cur).Normal ).Normal;

			var bisector = (inPrev + inNext).Normal;
			var cosHalf = Vector3.Dot( bisector, inPrev );
			var dist = MathF.Abs( cosHalf ) < 0.1f ? amount : amount / cosHalf;

			newPos[i] = cur + bisector * dist;
		}

		for ( int i = 0; i < n; i++ )
			mesh.SetVertexPosition( verts[i], newPos[i] );
	}
}
