using HalfEdgeMesh;

namespace Editor.MeshEditor;

/// <summary>
/// Draw a rectangle on a wall and push it in. The rectangle is carved across every front-facing face it overlaps
/// (so it can be bigger than a single face), then the carved region is pushed inward: a shallow push recesses it
/// with reveal walls, pushing past the wall thickness clamps to "Cut Through" and carves a welded opening (the
/// matching region on the back is removed too).
/// </summary>
[Alias( "tools.face-rect-tool" )]
public sealed partial class FaceRectTool( string returnTool = nameof( FaceTool ) ) : EditorTool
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

	// Rectangle in mesh-local space + basis, captured at carve time.
	MeshComponent _component;
	Vector3 _localNormal;
	Vector3 _origin, _u, _v;
	float _width, _height;

	List<FaceHandle> _inner = new();
	bool _dragging;
	Vector3 _pushStart;
	float _offset;
	float _thickness;
	bool _hasThickness;

	bool IsThroughCut => _offset < 0.0f && _hasThickness && -_offset >= _thickness - 0.01f;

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

	// ---- Stage 1: draw the rectangle ----------------------------------------

	void UpdateDrawRect()
	{
		if ( !_drawing )
		{
			var hover = MeshTrace.TraceFace( out var hitPos );
			if ( !hover.IsValid() )
				return;

			DrawFaceOutline( hover, Color.Yellow );

			hover.Component.Mesh.ComputeFaceNormal( hover.Handle, out var hoverNormal );
			var worldHoverNormal = hover.Transform.NormalToWorld( hoverNormal ).Normal;
			var hoverBasis = Rotation.LookAt( worldHoverNormal );
			var snapped = SnapToPlane( hitPos, hoverBasis );

			var dotSize = 3.0f * Gizmo.Camera.Position.Distance( snapped ) / 1000.0f;
			Gizmo.Draw.Color = Color.White;
			Gizmo.Draw.SolidSphere( snapped, dotSize );

			if ( Gizmo.WasLeftMousePressed )
			{
				_face = hover;
				_worldNormal = worldHoverNormal;
				_facePlane = new Plane( hitPos, _worldNormal );
				_basis = hoverBasis;
				_corner1 = snapped;
				_corner2 = snapped;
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
			Carve( rect );
		}
	}

	void Carve( Vector3[] worldRect )
	{
		if ( !_face.IsValid() || RectArea( worldRect ) < 1.0f )
		{
			Cancel();
			return;
		}

		_component = _face.Component;
		var transform = _face.Transform;
		var mesh = _component.Mesh;

		_localNormal = (_component.WorldRotation.Inverse * _worldNormal).Normal;
		var lr = worldRect.Select( p => transform.PointToLocal( p ) ).ToArray();
		_origin = lr[0];
		_u = (lr[1] - lr[0]).Normal;
		_v = (lr[3] - lr[0]).Normal;
		_width = (lr[1] - lr[0]).Length;
		_height = (lr[3] - lr[0]).Length;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( "Carve Rectangle" )
			.WithComponentChanges( _component )
			.Push() )
		{
			// Carve across all FRONT faces the rectangle overlaps (not the opposite side).
			CarveColumn( mesh, lr, front: true );
			_inner = GatherInner( mesh, front: true );

			mesh.ComputeFaceTextureCoordinatesFromParameters();
			_component.RebuildMesh();
		}

		if ( _inner.Count == 0 )
		{
			Cancel();
			return;
		}

		Selection.Clear();
		foreach ( var f in _inner )
			Selection.Add( new MeshFace( _component, f ) );

		// Push origin = world centre of the rectangle on the surface.
		_pushStart = transform.PointToWorld( _origin + _u * (_width * 0.5f) + _v * (_height * 0.5f) );
		_offset = 0.0f;
		_thickness = MeshPushPull.WallThickness( mesh, _inner[0] );
		_hasThickness = _thickness >= 1.0f;
		_stage = Stage.Push;
	}

	// ---- Stage 2: push the carved region ------------------------------------

	void UpdatePush()
	{
		if ( _component is null || !_component.IsValid() || _inner.Count == 0 )
		{
			Cancel();
			return;
		}

		if ( _dragging )
		{
			_offset = SnapOffset( ClosestDistanceAlongAxis( _pushStart, _worldNormal, Gizmo.CurrentRay ) );
			if ( _hasThickness && _offset < -_thickness )
				_offset = -_thickness;

			if ( !Gizmo.IsLeftMouseDown )
			{
				Commit();
				Cancel();
				return;
			}
		}
		else if ( Gizmo.WasLeftMousePressed )
		{
			_dragging = true;
			_offset = 0.0f;
		}

		DrawPushPreview();
	}

	void Commit()
	{
		var through = IsThroughCut;
		if ( !through && MathF.Abs( _offset ) < 0.01f )
			return;

		var mesh = _component.Mesh;
		var n = _localNormal;
		var faces = _inner.Where( f => f.IsValid ).ToArray();
		if ( faces.Length == 0 )
			return;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( through ? "Cut Window Through" : "Push Window" )
			.WithComponentChanges( _component )
			.Push() )
		{
			List<FaceHandle> backInner = null;
			if ( through )
			{
				// Carve and collect the matching region on the back side, to remove it.
				CarveColumn( mesh, RectLocal(), front: false );
				backInner = GatherInner( mesh, front: false );
			}

			// Extrude the front region by the push offset (negative = inward) -> reveal walls follow the carved edges.
			mesh.ExtrudeFaces( faces, out var capFaces, out var wallFaces, n * _offset );

			foreach ( var wall in wallFaces )
				mesh.TextureAlignToGrid( mesh.Transform, wall );

			if ( through )
			{
				var remove = new List<FaceHandle>( capFaces );
				if ( backInner is not null )
					remove.AddRange( backInner );

				mesh.RemoveFaces( remove );
				mesh.MergeVerticesWithinDistance( mesh.VertexHandles.ToList(), 0.1f, false, true, out _ );
				Selection.Clear();
			}
			else
			{
				Selection.Clear();
				foreach ( var f in capFaces )
					Selection.Add( new MeshFace( _component, f ) );
			}

			mesh.ComputeFaceTextureCoordinatesFromParameters();
			_component.RebuildMesh();
		}
	}

	// ---- Multi-face carve ---------------------------------------------------

	Vector3[] RectLocal()
	{
		return
		[
			_origin,
			_origin + _u * _width,
			_origin + _u * _width + _v * _height,
			_origin + _v * _height,
		];
	}

	void CarveColumn( PolygonMesh mesh, Vector3[] lr, bool front )
	{
		var center = (lr[0] + lr[1] + lr[2] + lr[3]) * 0.25f;
		var edges = new List<HalfEdgeHandle>();

		for ( int i = 0; i < 4; i++ )
		{
			var a = lr[i];
			var b = lr[(i + 1) % 4];
			var edgeDir = (b - a).Normal;
			var planeNormal = _localNormal.Cross( edgeDir ).Normal;
			if ( Vector3.Dot( planeNormal, center - a ) < 0 )
				planeNormal = -planeNormal;

			var plane = new Plane( planeNormal, Vector3.Dot( planeNormal, a ) );
			var candidates = GatherOverlapping( mesh, front );
			if ( candidates.Count > 0 )
				mesh.ClipFacesByPlaneAndCap( candidates, plane, removeFacesBehindPlane: false, attemptToCap: false, edges );
		}
	}

	List<FaceHandle> GatherOverlapping( PolygonMesh mesh, bool front )
	{
		const float margin = 1.0f;
		var result = new List<FaceHandle>();

		foreach ( var face in mesh.FaceHandles )
		{
			if ( !MatchesSide( mesh, face, front ) )
				continue;

			float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
			foreach ( var p in mesh.GetFaceVertexPositions( face, Transform.Zero ) )
			{
				var rel = p - _origin;
				var cu = Vector3.Dot( rel, _u );
				var cv = Vector3.Dot( rel, _v );
				minU = MathF.Min( minU, cu ); maxU = MathF.Max( maxU, cu );
				minV = MathF.Min( minV, cv ); maxV = MathF.Max( maxV, cv );
			}

			if ( maxU < -margin || minU > _width + margin || maxV < -margin || minV > _height + margin )
				continue;

			result.Add( face );
		}

		return result;
	}

	List<FaceHandle> GatherInner( PolygonMesh mesh, bool front )
	{
		const float inset = 0.5f;
		var result = new List<FaceHandle>();

		foreach ( var face in mesh.FaceHandles )
		{
			if ( !MatchesSide( mesh, face, front ) )
				continue;

			var rel = mesh.GetFaceCenter( face ) - _origin;
			var cu = Vector3.Dot( rel, _u );
			var cv = Vector3.Dot( rel, _v );

			if ( cu >= inset && cu <= _width - inset && cv >= inset && cv <= _height - inset )
				result.Add( face );
		}

		return result;
	}

	bool MatchesSide( PolygonMesh mesh, FaceHandle face, bool front )
	{
		mesh.ComputeFaceNormal( face, out var fn );
		var facing = Vector3.Dot( fn, _localNormal );

		// Distance of the face from the clicked plane along the normal (0 = on the clicked surface).
		var dist = Vector3.Dot( mesh.GetFaceCenter( face ) - _origin, _localNormal );

		const float planeTolerance = 2.0f;

		if ( front )
		{
			// Coplanar with the clicked face — not a parallel wall behind, not the back side.
			return facing > 0.9f && MathF.Abs( dist ) < planeTolerance;
		}

		// Back side: facing the opposite way and sitting at the back plane (one wall-thickness behind).
		return facing < -0.9f && MathF.Abs( dist + _thickness ) < planeTolerance;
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

	static float RectArea( Vector3[] rect )
	{
		return (rect[1] - rect[0]).Length * (rect[3] - rect[0]).Length;
	}

	Vector3 SnapToPlane( Vector3 point ) => SnapToPlane( point, _basis );

	static Vector3 SnapToPlane( Vector3 point, Rotation basis )
	{
		var local = point * basis.Inverse;
		local = Gizmo.Snap( local, new Vector3( 0, 1, 1 ) );
		return local * basis;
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
		var through = IsThroughCut;
		var delta = _worldNormal * _offset;

		Gizmo.Draw.Color = through ? Color.Red : Color.Orange;
		Gizmo.Draw.LineThickness = 2;

		var transform = _component.WorldTransform;
		foreach ( var f in _inner )
		{
			if ( !f.IsValid )
				continue;

			var verts = _component.Mesh.GetFaceVertexPositions( f, transform ).ToArray();
			for ( int i = 0; i < verts.Length; ++i )
			{
				var a = verts[i];
				var b = verts[(i + 1) % verts.Length];
				Gizmo.Draw.Line( a, b );
				Gizmo.Draw.Line( a + delta, b + delta );
				Gizmo.Draw.Line( a, a + delta );
			}
		}

		var label = through ? "Cut Through" : $"{_offset:0.#}";
		Gizmo.Draw.ScreenText( label, Gizmo.Camera.ToScreen( _pushStart + delta ), size: 16 );
	}
}
