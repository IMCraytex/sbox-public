namespace Editor.MeshEditor;

partial class FaceRectTool
{
	public override Widget CreateToolSidebar()
	{
		return new FaceRectToolWidget( this );
	}

	public class FaceRectToolWidget : ToolSidebarWidget
	{
		readonly FaceRectTool _tool;

		public FaceRectToolWidget( FaceRectTool tool ) : base()
		{
			_tool = tool;

			AddTitle( "Rectangle / Window", "crop_square" );

			var group = AddGroup( "How to use" );
			group.Add( new Label { Text = "Drag a rectangle on a face." } );
			group.Add( new Label { Text = "Then drag to push it inward." } );
			group.Add( new Label { Text = "Push past the back wall to cut a window." } );

			{
				var row = Layout.AddRow();
				row.Spacing = 4;

				var done = new Button( "Done", "done" );
				done.Clicked = () => _tool.Cancel();
				row.Add( done );
			}

			Layout.AddStretchCell();

			AddShortcuts( ("Finish", "Esc") );
		}
	}
}
