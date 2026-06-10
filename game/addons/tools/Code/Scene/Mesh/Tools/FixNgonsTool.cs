using HalfEdgeMesh;

namespace Editor.MeshEditor;

/// <summary>
/// Finds faces with too many sides (n-gons) and splits them into simpler faces by fan-triangulating from
/// the first vertex. Operates on the selected mesh(es) or just the selected faces. Fully undoable.
/// Built on the public ConnectVertices, so it's addon-side.
/// </summary>
[Title( "Fix N-gons" )]
[Icon( "healing" )]
[Alias( "tools.fix-ngons-tool" )]
[Group( "9" )]
public sealed class FixNgonsTool : EditorTool
{
	[Hide] private readonly MeshTool _meshTool;

	public FixNgonsTool( MeshTool tool )
	{
		_meshTool = tool;
	}

	/// <summary>Faces with more sides than this are split. 4 keeps quads and triangles, only fixing 5+ sided faces.</summary>
	[Property, Title( "Max Sides" ), Range( 3, 16 ), Step( 1 )]
	public int MaxSides { get; set; } = 4;

	/// <summary>Only fix the currently selected faces instead of every face in the mesh.</summary>
	[Property, Title( "Selected Faces Only" )]
	public bool SelectedFacesOnly { get; set; } = false;

	public override void OnEnabled()
	{
		base.OnEnabled();
		AllowGameObjectSelection = false;
	}

	public override void OnUpdate()
	{
		// Highlight the n-gons that would be fixed.
		using ( Gizmo.Scope( "FixNgonsPreview" ) )
		{
			Gizmo.Draw.IgnoreDepth = true;
			Gizmo.Draw.Color = Color.Orange.WithAlpha( 0.8f );
			Gizmo.Draw.LineThickness = 3;

			foreach ( var (component, face) in EnumerateTargetFaces() )
			{
				if ( CountSides( component.Mesh, face ) <= MaxSides )
					continue;

				foreach ( var edge in component.Mesh.GetFaceEdges( face ) )
				{
					component.Mesh.GetEdgeVertexPositions( edge, component.WorldTransform, out var a, out var b );
					Gizmo.Draw.Line( a, b );
				}
			}
		}
	}

	private static int CountSides( PolygonMesh mesh, FaceHandle face )
	{
		mesh.GetVerticesConnectedToFace( face, out var verts );
		return verts.Length;
	}

	private IEnumerable<(MeshComponent Component, FaceHandle Face)> EnumerateTargetFaces()
	{
		if ( SelectedFacesOnly )
		{
			foreach ( var face in Selection.OfType<MeshFace>() )
			{
				if ( face.IsValid() )
					yield return (face.Component, face.Handle);
			}

			yield break;
		}

		foreach ( var component in GetTargetComponents() )
		{
			foreach ( var face in component.Mesh.FaceHandles )
				yield return (component, face);
		}
	}

	private IEnumerable<MeshComponent> GetTargetComponents()
	{
		var components = new HashSet<MeshComponent>();

		foreach ( var face in Selection.OfType<MeshFace>() )
		{
			if ( face.IsValid() )
				components.Add( face.Component );
		}

		foreach ( var go in Selection.OfType<GameObject>() )
		{
			var mc = go.GetComponent<MeshComponent>();
			if ( mc.IsValid() )
				components.Add( mc );
		}

		return components;
	}

	public void FixNgons()
	{
		// Snapshot the work list before mutating, grouped by component.
		var byComponent = EnumerateTargetFaces()
			.GroupBy( x => x.Component )
			.ToList();

		if ( byComponent.Count == 0 )
			return;

		var components = byComponent.Select( g => g.Key ).ToArray();

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( "Fix N-gons" )
			.WithComponentChanges( components )
			.Push() )
		{
			foreach ( var group in byComponent )
			{
				var mesh = group.Key.Mesh;
				var faces = group.Select( x => x.Face ).ToArray();

				foreach ( var face in faces )
				{
					if ( !face.IsValid )
						continue;

					Triangulate( mesh, face );
				}

				mesh.ComputeFaceTextureCoordinatesFromParameters();
			}
		}
	}

	private void Triangulate( PolygonMesh mesh, FaceHandle face )
	{
		mesh.GetVerticesConnectedToFace( face, out var verts );
		if ( verts.Length <= MaxSides )
			return;

		// Fan from the first vertex: connect it to every non-adjacent vertex. ConnectVertices re-finds the
		// shared face each call, so this peels triangles off a convex n-gon.
		var pivot = verts[0];
		for ( int i = 2; i < verts.Length - 1; i++ )
			mesh.ConnectVertices( pivot, verts[i], out _ );
	}

	public override Widget CreateToolSidebar()
	{
		var widget = new ToolSidebarWidget();
		widget.AddTitle( "Fix N-gons", "healing" );

		var group = widget.AddGroup( "Settings" );

		var sheet = new ControlSheet();
		sheet.AddObject( this.GetSerialized(), p =>
			p.Name is nameof( MaxSides ) or nameof( SelectedFacesOnly ) );
		group.Add( sheet );

		widget.CreateButton( "Fix N-gons", "healing", "", FixNgons, true, group );

		group.Add( new Label { Text = "Highlighted faces will be triangulated." } );

		widget.Layout.AddStretchCell();
		return widget;
	}
}
