using System.Collections.Generic;
using System.Linq;
using HalfEdgeMesh;

namespace GameObjects.Components;

[TestClass]
public class PolygonMeshSplitRectTests
{
	static PolygonMesh MakeQuad( float size, out FaceHandle face )
	{
		var mesh = new PolygonMesh();
		var verts = mesh.AddVertices(
		[
			new Vector3( 0, 0, 0 ),
			new Vector3( size, 0, 0 ),
			new Vector3( size, size, 0 ),
			new Vector3( 0, size, 0 ),
		] );

		face = mesh.AddFace( verts );
		return mesh;
	}

	static List<Vector3> Rect( float min, float max ) =>
	[
		new Vector3( min, min, 0 ),
		new Vector3( max, min, 0 ),
		new Vector3( max, max, 0 ),
		new Vector3( min, max, 0 ),
	];

	[TestMethod]
	public void SplitsInteriorRectIntoOwnFace()
	{
		var mesh = MakeQuad( 100, out var face );

		var inner = mesh.SplitInteriorRectFromFace( face, Rect( 25, 75 ) );

		Assert.IsTrue( inner.IsValid, "Inner rectangle face should be valid" );

		// 1 original face becomes 5 (inner rect + four border strips)
		Assert.AreEqual( 5, mesh.FaceHandles.Count() );

		// The inner face is exactly the 25..75 rectangle: 4 verts centered at (50,50)
		mesh.GetVerticesConnectedToFace( inner, out var innerVerts );
		Assert.AreEqual( 4, innerVerts.Length );

		var center = mesh.GetFaceCenter( inner );
		Assert.IsTrue( center.AlmostEqual( new Vector3( 50, 50, 0 ) ), $"Unexpected inner center {center}" );
	}

	[TestMethod]
	public void RejectsRectExtendingOutsideFace()
	{
		var mesh = MakeQuad( 100, out var face );

		// Corners reach 150 which is outside the 0..100 face.
		var inner = mesh.SplitInteriorRectFromFace( face, Rect( 25, 150 ) );

		Assert.IsFalse( inner.IsValid );
		Assert.AreEqual( 1, mesh.FaceHandles.Count(), "Face should be untouched when the rect doesn't fit" );
	}

	[TestMethod]
	public void RejectsDegenerateRect()
	{
		var mesh = MakeQuad( 100, out var face );

		// Zero-area rectangle.
		var inner = mesh.SplitInteriorRectFromFace( face, Rect( 50, 50 ) );

		Assert.IsFalse( inner.IsValid );
		Assert.AreEqual( 1, mesh.FaceHandles.Count() );
	}

	[TestMethod]
	public void RejectsWrongPointCount()
	{
		var mesh = MakeQuad( 100, out var face );

		var tri = new List<Vector3>
		{
			new Vector3( 25, 25, 0 ),
			new Vector3( 75, 25, 0 ),
			new Vector3( 50, 75, 0 ),
		};

		var inner = mesh.SplitInteriorRectFromFace( face, tri );

		Assert.IsFalse( inner.IsValid );
	}
}
