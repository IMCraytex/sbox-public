namespace Editor.MeshEditor;

partial class SmartExtrudeTool
{
	public override Widget CreateToolSidebar()
	{
		return new SmartExtrudeToolWidget( this );
	}

	public class SmartExtrudeToolWidget : ToolSidebarWidget
	{
		readonly SmartExtrudeTool _tool;

		public SmartExtrudeToolWidget( SmartExtrudeTool tool ) : base()
		{
			_tool = tool;

			AddTitle( "Smart Extrude", "open_in_full" );

			var group = AddGroup( "Extrude" );

			var sheet = new ControlSheet();
			sheet.AddObject( _tool.GetSerialized(), p =>
				p.Name is nameof( SmartExtrudeTool.Depth ) or nameof( SmartExtrudeTool.AsNewMesh ) );
			group.Add( sheet );

			{
				var row = group.AddRow();
				row.Spacing = 4;

				var apply = new Button( "Apply", "done" );
				apply.Clicked = () => _tool.Apply();
				row.Add( apply );

				var cancel = new Button( "Cancel", "close" );
				cancel.Clicked = () => _tool.Cancel();
				row.Add( cancel );
			}

			group.Add( new Label { Text = "Connected faces extrude as one welded region." } );

			Layout.AddStretchCell();
		}
	}
}
