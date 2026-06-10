using HalfEdgeMesh;

namespace Editor.MeshEditor;

/// <summary>
/// Extrudes all selected faces as one welded region with mitered corners. Each face moves along its own normal
/// and shared corner vertices land on the miter intersection, so a connected run of faces — like a hallway trim
/// that turns corners — joins naturally instead of shearing or overlapping the way face-by-face extrudes do.
/// Adjust depth with a slider (live preview matches the result), optionally output as a new object.
/// </summary>
[Alias( "tools.smart-extrude-tool" )]
public sealed partial class SmartExtrudeTool( string returnTool = nameof( FaceTool ) ) : EditorTool
{
	[Property, Title( "Depth" ), Range( 0f, 256f, slider: true )]
	public float Depth { get; set; } = 32.0f;

	[Property, Title( "Extrude As New Mesh" )]
	public bool AsNewMesh { get; set; } = false;

	private MeshFace[] _faces;

	public override void OnEnabled()
	{
		_faces = Selection.OfType<MeshFace>().Where( f => f.IsValid() ).ToArray();
	}

	public override void OnUpdate()
	{
		if ( Application.IsKeyDown( KeyCode.Escape ) )
		{
			Cancel();
			return;
		}

		if ( _faces is null || _faces.Length == 0 )
			return;

		using ( Gizmo.Scope( "SmartExtrudePreview" ) )
		{
			Gizmo.Draw.IgnoreDepth = true;
			Gizmo.Draw.Color = AsNewMesh ? Color.Cyan : Color.Green;
			Gizmo.Draw.LineThickness = 2;

			foreach ( var group in _faces.GroupBy( f => f.Component ) )
			{
				var mesh = group.Key.Mesh;
				var transform = group.Key.WorldTransform;
				var offsets = ComputeMiterOffsets( mesh, group.Select( f => f.Handle ).ToList(), Depth );

				foreach ( var face in group )
				{
					if ( !face.IsValid() )
						continue;

					mesh.GetVerticesConnectedToFace( face.Handle, out var verts );
					var n = verts.Length;

					for ( int i = 0; i < n; i++ )
					{
						var va = verts[i];
						var vb = verts[(i + 1) % n];

						var pa = mesh.GetVertexPosition( va );
						var pb = mesh.GetVertexPosition( vb );

						var wa = transform.PointToWorld( pa );
						var wb = transform.PointToWorld( pb );
						var ta = transform.PointToWorld( pa + OffsetOf( offsets, va ) );
						var tb = transform.PointToWorld( pb + OffsetOf( offsets, vb ) );

						Gizmo.Draw.Line( wa, wb );
						Gizmo.Draw.Line( ta, tb );
						Gizmo.Draw.Line( wa, ta );
					}
				}
			}
		}
	}

	private static Vector3 OffsetOf( Dictionary<VertexHandle, Vector3> offsets, VertexHandle v ) =>
		offsets.TryGetValue( v, out var o ) ? o : Vector3.Zero;

	/// <summary>
	/// For every vertex of the given faces, the local-space offset that pushes each incident face's plane out by
	/// <paramref name="depth"/> along its normal — i.e. the mitered offset at corners (and just normal*depth on flats).
	/// </summary>
	private static Dictionary<VertexHandle, Vector3> ComputeMiterOffsets( PolygonMesh mesh, IReadOnlyList<FaceHandle> faces, float depth )
	{
		var normalsByVertex = new Dictionary<VertexHandle, List<Vector3>>();

		foreach ( var face in faces )
		{
			if ( !face.IsValid )
				continue;

			mesh.ComputeFaceNormal( face, out var normal );
			mesh.GetVerticesConnectedToFace( face, out var verts );

			foreach ( var vertex in verts )
			{
				if ( !normalsByVertex.TryGetValue( vertex, out var list ) )
				{
					list = new List<Vector3>();
					normalsByVertex[vertex] = list;
				}

				list.Add( normal );
			}
		}

		var offsets = new Dictionary<VertexHandle, Vector3>();

		foreach ( var (vertex, normals) in normalsByVertex )
		{
			var sum = Vector3.Zero;
			foreach ( var n in normals )
				sum += n;

			var dir = sum.Normal;

			// Average projection of the bisector onto the incident normals; scale so each plane moves out by depth.
			var dot = 0.0f;
			foreach ( var n in normals )
				dot += Vector3.Dot( dir, n );
			dot /= normals.Count;

			if ( dot < 0.1f )
				dot = 1.0f;

			offsets[vertex] = dir * (depth / dot);
		}

		return offsets;
	}

	private static void ExtrudeRegionMitered( PolygonMesh mesh, FaceHandle[] faces, float depth, out List<FaceHandle> topFaces )
	{
		// Extrude with zero offset to build the welded top region + side walls, then miter the top vertices outward.
		mesh.ExtrudeFaces( faces, out topFaces, out var wallFaces, Vector3.Zero );

		var offsets = ComputeMiterOffsets( mesh, topFaces, depth );
		foreach ( var (vertex, offset) in offsets )
			mesh.SetVertexPosition( vertex, mesh.GetVertexPosition( vertex ) + offset );

		// The side walls had their texture aligned while they were still zero-height (degenerate), which leaves
		// them stretched. Re-align to the world grid now that they have real geometry. The top faces keep the
		// source face's projection so they stay continuous with it.
		foreach ( var wall in wallFaces )
			mesh.TextureAlignToGrid( mesh.Transform, wall );
	}

	public void Apply()
	{
		if ( _faces is null || _faces.Length == 0 || Depth.AlmostEqual( 0.0f ) )
		{
			Cancel();
			return;
		}

		using var scope = SceneEditorSession.Scope();

		if ( AsNewMesh )
			ApplyAsNewMesh();
		else
			ApplyAttached();

		EditorToolManager.SetSubTool( returnTool );
	}

	private void ApplyAttached()
	{
		var components = _faces.Select( f => f.Component ).Distinct().ToArray();

		using ( SceneEditorSession.Active.UndoScope( "Smart Extrude" )
			.WithComponentChanges( components )
			.Push() )
		{
			Selection.Clear();

			foreach ( var group in _faces.GroupBy( f => f.Component ) )
			{
				var component = group.Key;
				var mesh = component.Mesh;

				ExtrudeRegionMitered( mesh, group.Select( f => f.Handle ).ToArray(), Depth, out var topFaces );
				mesh.ComputeFaceTextureCoordinatesFromParameters();
				component.RebuildMesh();

				foreach ( var hFace in topFaces )
					Selection.Add( new MeshFace( component, hFace ) );
			}
		}
	}

	private void ApplyAsNewMesh()
	{
		using ( SceneEditorSession.Active.UndoScope( "Smart Extrude (New Mesh)" )
			.WithGameObjectCreations()
			.Push() )
		{
			Selection.Clear();

			var created = new List<GameObject>();

			foreach ( var group in _faces.GroupBy( f => f.Component ) )
			{
				var component = group.Key;
				var sourceMesh = component.Mesh;

				var newMesh = new PolygonMesh();
				newMesh.SetSmoothingAngle( 40.0f );

				// Match the source's space so copied texture parameters stay valid.
				newMesh.Transform = sourceMesh.Transform;

				// Weld the copy: reuse one new vertex per shared source vertex so adjacent faces stay connected
				// (otherwise the corners can't miter and internal edges get walled).
				var vertexMap = new Dictionary<VertexHandle, VertexHandle>();

				foreach ( var face in group )
				{
					sourceMesh.GetVerticesConnectedToFace( face.Handle, out var sourceVerts );
					if ( sourceVerts.Length < 3 )
						continue;

					var handles = new VertexHandle[sourceVerts.Length];
					for ( int i = 0; i < sourceVerts.Length; i++ )
					{
						var sv = sourceVerts[i];
						if ( !vertexMap.TryGetValue( sv, out var nv ) )
						{
							nv = newMesh.AddVertices( [sourceMesh.GetVertexPosition( sv )] )[0];
							vertexMap[sv] = nv;
						}

						handles[i] = nv;
					}

					var hFace = newMesh.AddFace( handles );
					if ( !hFace.IsValid )
						continue;

					newMesh.SetFaceMaterial( hFace, face.Material );

					// Copy the source face's texture projection so the new slab matches (and the walls inherit a
					// sane scale to re-align from).
					sourceMesh.GetFaceTextureParameters( face.Handle, out var axisU, out var axisV, out var scale );
					newMesh.SetFaceTextureParameters( hFace, axisU, axisV, scale );
				}

				ExtrudeRegionMitered( newMesh, newMesh.FaceHandles.ToArray(), Depth, out _ );
				newMesh.ComputeFaceTextureCoordinatesFromParameters();

				var go = new GameObject( true, $"{component.GameObject.Name} Extrude" );
				go.WorldTransform = component.WorldTransform;
				go.MakeNameUnique();

				var mc = go.Components.Create<MeshComponent>( false );
				mc.Mesh = newMesh;
				mc.Enabled = true;

				created.Add( go );
			}

			foreach ( var go in created )
				Selection.Add( go );
		}
	}

	public void Cancel()
	{
		EditorToolManager.SetSubTool( returnTool );
	}
}
