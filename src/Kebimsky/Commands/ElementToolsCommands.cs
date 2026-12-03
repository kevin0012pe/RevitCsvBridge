using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace Kebimsky.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class ChangeElementTypeCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ElementToolsController.OpenTypeChange(commandData, ref message);
}

[Transaction(TransactionMode.Manual)]
public sealed class CleanRoomTagsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ElementToolsController.OpenTagCleanup(commandData, ref message);
}

[Transaction(TransactionMode.Manual)]
public sealed class MoveElementsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ElementToolsController.OpenMove(commandData, ref message);
}
