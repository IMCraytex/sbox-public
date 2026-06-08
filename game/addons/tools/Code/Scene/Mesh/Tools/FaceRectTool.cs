namespace Editor.MeshEditor;

/// <summary>
/// SketchUp-style rectangle tool. Draw a rectangle on an existing face; it is split out as its own face
/// (via <see cref="PolygonMesh.SplitInteriorRectFromFace"/>) and can then be pushed inward to form a
/// window recess. Launched from the Face tool and returns to it when finished or cancelled.
/// </summary>
[Alias( "tools.face-rect-tool" )]
public sealed class FaceRectTool( string returnTool = nameof( FaceTool ) ) : EditorTool
{
	enum Stage
	{
		DrawRect,
		Push
	}

	Stage _stage = Stage.DrawRect;

	MeshFace _face;
	Plane _facePlane;
	Rotation _basis;
	Vector3 _worldNormal;

	bool _drawing;
	Vector3 _corner1;
	Vector3 _corner2;

	MeshFace _inner;
	bool _dragging;
	Vector3 _pushStart;
	float _offset;

	public override void OnUpdate()
	{
		if ( Application.IsKeyDown( KeyCode.Escape ) )
		{
			Cancel();
			return;
		}

		Gizmo.Draw.IgnoreDepth = true;

		if ( _stage == Stage.DrawRect )
			UpdateDrawRect();
		else
			UpdatePush();
	}

	// ---- Stage 1: draw the rectangle on a face ------------------------------

	void UpdateDrawRect()
	{
		if ( !_drawing )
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
				_facePlane = new Plane( hitPos, _worldNormal );

				var vAxis = SelectionTool.ComputeTextureVAxis( _worldNormal );
				_basis = Rotation.LookAt( _worldNormal, vAxis * -1.0f );

				_corner1 = SnapToPlane( hitPos );
				_corner2 = _corner1;
				_drawing = true;
			}

			return;
		}

		if ( _facePlane.TryTrace( Gizmo.CurrentRay, out var point, true ) )
			_corner2 = SnapToPlane( point );

		var rect = BuildRect();
		DrawRectPreview( rect );

		if ( !Gizmo.IsLeftMouseDown )
		{
			_drawing = false;
			TrySplit( rect );
		}
	}

	void TrySplit( Vector3[] worldRect )
	{
		if ( !_face.IsValid() )
		{
			Cancel();
			return;
		}

		var component = _face.Component;
		var transform = _face.Transform;
		var localRect = worldRect.Select( p => transform.PointToLocal( p ) ).ToList();

		using var scope = SceneEditorSession.Scope();

		FaceHandle inner = default;

		using ( SceneEditorSession.Active.UndoScope( "Split Rectangle" )
			.WithComponentChanges( component )
			.Push() )
		{
			inner = component.Mesh.SplitInteriorRectFromFace( _face.Handle, localRect );
			component.Mesh.ComputeFaceTextureCoordinatesFromParameters();
			component.RebuildMesh();
		}

		if ( !inner.IsValid )
		{
			// Rectangle didn't fit inside the face; let the user try again.
			_face = default;
			return;
		}

		_inner = new MeshFace( component, inner );
		Selection.Clear();
		Selection.Add( _inner );

		_stage = Stage.Push;
		_pushStart = transform.PointToWorld( _inner.Center );
		_offset = 0.0f;
	}

	// ---- Stage 2: push the new face inward ----------------------------------

	void UpdatePush()
	{
		if ( !_inner.IsValid() )
		{
			Cancel();
			return;
		}

		DrawFaceOutline( _inner, Color.Cyan );

		if ( !_dragging )
		{
			if ( Gizmo.WasLeftMousePressed )
			{
				_dragging = true;
				_offset = 0.0f;
			}

			return;
		}

		_offset = SnapOffset( ClosestDistanceAlongAxis( _pushStart, _worldNormal, Gizmo.CurrentRay ) );
		DrawPushPreview();

		if ( !Gizmo.IsLeftMouseDown )
		{
			Commit();
			Cancel();
		}
	}

	void Commit()
	{
		if ( MathF.Abs( _offset ) < 0.01f || !_inner.IsValid() )
			return;

		var component = _inner.Component;
		var handle = _inner.Handle;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( "Push Window" )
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
		_drawing = false;
		_dragging = false;
		EditorToolManager.SetSubTool( returnTool );
	}

	// ---- Helpers ------------------------------------------------------------

	Vector3[] BuildRect()
	{
		var u = _basis.Right;
		var v = _basis.Up;

		var delta = _corner2 - _corner1;
		var du = u * Vector3.Dot( delta, u );
		var dv = v * Vector3.Dot( delta, v );

		return
		[
			_corner1,
			_corner1 + du,
			_corner1 + du + dv,
			_corner1 + dv,
		];
	}

	Vector3 SnapToPlane( Vector3 point )
	{
		var local = point * _basis.Inverse;
		local = Gizmo.Snap( local, new Vector3( 0, 1, 1 ) );
		return local * _basis;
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

	void DrawRectPreview( Vector3[] rect )
	{
		Gizmo.Draw.Color = Color.White;
		Gizmo.Draw.LineThickness = 2;
		for ( int i = 0; i < rect.Length; ++i )
			Gizmo.Draw.Line( rect[i], rect[(i + 1) % rect.Length] );
	}

	void DrawPushPreview()
	{
		var verts = _inner.Component.Mesh.GetFaceVertexPositions( _inner.Handle, _inner.Transform ).ToArray();
		if ( verts.Length < 2 )
			return;

		var delta = _worldNormal * _offset;

		Gizmo.Draw.Color = Color.Orange;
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
