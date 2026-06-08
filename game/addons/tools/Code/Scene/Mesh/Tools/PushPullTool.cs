namespace Editor.MeshEditor;

/// <summary>
/// SketchUp-style push/pull. Hover a face and drag along its normal to extrude it outward (pull)
/// or push it inward (recess). Reuses <see cref="PolygonMesh.ExtrudeFaces"/> so connecting walls are
/// created automatically. Launched from the Face tool and returns to it when cancelled.
/// </summary>
[Alias( "tools.pushpull-tool" )]
public sealed class PushPullTool( string returnTool = nameof( FaceTool ) ) : EditorTool
{
	MeshFace _face;
	bool _dragging;
	Vector3 _startWorld;
	Vector3 _worldNormal;
	float _offset;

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

		DrawPreview();

		if ( !Gizmo.IsLeftMouseDown )
		{
			Commit();
			_dragging = false;
		}
	}

	void Commit()
	{
		if ( MathF.Abs( _offset ) < 0.01f || !_face.IsValid() )
			return;

		var component = _face.Component;
		var handle = _face.Handle;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( "Push/Pull Face" )
			.WithComponentChanges( component )
			.Push() )
		{
			var localOffset = component.WorldRotation.Inverse * (_worldNormal * _offset);
			component.Mesh.ExtrudeFaces( [handle], out var newFaces, out _, localOffset );
			component.Mesh.ComputeFaceTextureCoordinatesFromParameters();
			component.RebuildMesh();

			Selection.Clear();
			foreach ( var hFace in newFaces )
				Selection.Add( new MeshFace( component, hFace ) );
		}
	}

	void Cancel()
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

	/// <summary>
	/// Parameter (distance) along the axis (origin + t*dir) closest to the given ray.
	/// </summary>
	static float ClosestDistanceAlongAxis( Vector3 origin, Vector3 dir, Ray ray )
	{
		var w0 = origin - ray.Position;
		var b = Vector3.Dot( dir, ray.Forward );
		var d = Vector3.Dot( dir, w0 );
		var e = Vector3.Dot( ray.Forward, w0 );

		var denom = 1.0f - b * b; // dir and ray.Forward are unit length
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

		var delta = _worldNormal * _offset;

		Gizmo.Draw.Color = _offset >= 0 ? Color.Green : Color.Orange;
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
		Gizmo.Draw.ScreenText( $"{_offset:0.#}", Gizmo.Camera.ToScreen( center + delta ), size: 16 );
	}
}
