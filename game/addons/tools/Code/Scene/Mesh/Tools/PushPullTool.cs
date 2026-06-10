using HalfEdgeMesh;

namespace Editor.MeshEditor;

/// <summary>
/// SketchUp-style push/pull. Hover a face and drag along its normal. Coplanar-bounded faces extrude (clean
/// recess/bump with reveal walls); faces bounded by transverse walls slide so those walls stretch to follow.
/// Push a coplanar-bounded face past the opposite surface and it clamps to "Cut Through", carving a welded
/// opening. All behaviour comes from the shared <see cref="MeshPushPull"/> core. Launched from the Face tool.
/// </summary>
[Alias( "tools.pushpull-tool" )]
public sealed partial class PushPullTool( string returnTool = nameof( FaceTool ) ) : EditorTool
{
	MeshFace _face;
	bool _dragging;
	Vector3 _startWorld;
	Vector3 _worldNormal;
	float _offset;
	float _thickness;
	bool _coplanar;

	bool IsThroughCut => _offset < 0.0f && _coplanar && _thickness >= 1.0f && -_offset >= _thickness - 0.01f;

	public override void OnUpdate()
	{
		if ( Application.IsKeyDown( KeyCode.Escape ) )
		{
			Cancel();
			return;
		}

		Gizmo.Draw.IgnoreDepth = true;

		if ( _dragging )
			UpdateDrag();
		else
			UpdateHover();
	}

	void UpdateHover()
	{
		var hover = MeshTrace.TraceFace( out var hitPos );
		if ( !hover.IsValid() )
			return;

		DrawFaceOutline( hover, Color.Yellow );

		if ( Gizmo.WasLeftMousePressed )
		{
			hover.Component.Mesh.ComputeFaceNormal( hover.Handle, out var localNormal );

			_face = hover;
			_worldNormal = hover.Transform.NormalToWorld( localNormal ).Normal;
			_startWorld = hitPos;
			_offset = 0.0f;
			_dragging = true;
			_thickness = MeshPushPull.WallThickness( hover.Component.Mesh, hover.Handle );
			_coplanar = MeshPushPull.HasCoplanarNeighbour( hover.Component.Mesh, hover.Handle );
		}
	}

	void UpdateDrag()
	{
		if ( !_face.IsValid() )
		{
			_dragging = false;
			return;
		}

		_offset = SnapOffset( ClosestDistanceAlongAxis( _startWorld, _worldNormal, Gizmo.CurrentRay ) );

		// Clamp an inward push so it lands exactly on a clean through-cut rather than overshooting.
		if ( _coplanar && _thickness >= 1.0f && _offset < -_thickness )
			_offset = -_thickness;

		DrawPreview();

		if ( !Gizmo.IsLeftMouseDown )
		{
			Commit();
			_dragging = false;
		}
	}

	void Commit()
	{
		if ( !_face.IsValid() )
			return;

		if ( !IsThroughCut && MathF.Abs( _offset ) < 0.01f )
			return;

		var component = _face.Component;
		var handle = _face.Handle;
		var through = IsThroughCut;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( through ? "Push Through (Cut Hole)" : "Push/Pull Face" )
			.WithComponentChanges( component )
			.Push() )
		{
			MeshPushPull.Apply( component, handle, _offset, allowThrough: true, out var newFaces );

			component.Mesh.ComputeFaceTextureCoordinatesFromParameters();
			component.RebuildMesh();

			Selection.Clear();
			foreach ( var hFace in newFaces )
				Selection.Add( new MeshFace( component, hFace ) );
		}
	}

	internal void Cancel()
	{
		_dragging = false;
		_face = default;
		EditorToolManager.SetSubTool( returnTool );
	}

	static float SnapOffset( float offset )
	{
		var grid = EditorScene.GizmoSettings.GridSpacing;
		if ( grid > 0 && !Gizmo.IsCtrlPressed )
			offset = MathF.Round( offset / grid ) * grid;

		return offset;
	}

	static float ClosestDistanceAlongAxis( Vector3 origin, Vector3 dir, Ray ray )
	{
		var w0 = origin - ray.Position;
		var b = Vector3.Dot( dir, ray.Forward );
		var d = Vector3.Dot( dir, w0 );
		var e = Vector3.Dot( ray.Forward, w0 );

		var denom = 1.0f - b * b;
		if ( MathF.Abs( denom ) < 1e-5f )
			return 0.0f;

		return (b * e - d) / denom;
	}

	void DrawFaceOutline( MeshFace face, Color color )
	{
		var verts = face.Component.Mesh.GetFaceVertexPositions( face.Handle, face.Transform ).ToArray();
		if ( verts.Length < 2 )
			return;

		Gizmo.Draw.Color = color;
		Gizmo.Draw.LineThickness = 2;
		for ( int i = 0; i < verts.Length; ++i )
			Gizmo.Draw.Line( verts[i], verts[(i + 1) % verts.Length] );
	}

	void DrawPreview()
	{
		var verts = _face.Component.Mesh.GetFaceVertexPositions( _face.Handle, _face.Transform ).ToArray();
		if ( verts.Length < 2 )
			return;

		var through = IsThroughCut;
		var drawOffset = through ? -_thickness : _offset;
		var delta = _worldNormal * drawOffset;

		Gizmo.Draw.Color = through ? Color.Red : (_offset >= 0 ? Color.Green : Color.Orange);
		Gizmo.Draw.LineThickness = 2;

		for ( int i = 0; i < verts.Length; ++i )
		{
			var a = verts[i];
			var b = verts[(i + 1) % verts.Length];

			Gizmo.Draw.Line( a, b );
			Gizmo.Draw.Line( a + delta, b + delta );
			Gizmo.Draw.Line( a, a + delta );
		}

		var center = verts.Aggregate( Vector3.Zero, ( sum, v ) => sum + v ) / verts.Length;
		var label = through ? "Cut Through" : $"{_offset:0.#}";
		Gizmo.Draw.ScreenText( label, Gizmo.Camera.ToScreen( center + delta ), size: 16 );
	}
}
