using System.Runtime.InteropServices;

namespace HddWipeTool;

public partial class MainWindow
{
    private Request? currentPlan;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
