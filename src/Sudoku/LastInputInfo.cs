using System.Runtime.InteropServices;

namespace Sudoku;

[StructLayout(LayoutKind.Sequential)]
public struct LastInputInfo
{
    public uint Size;
    
    public uint Time;
}
