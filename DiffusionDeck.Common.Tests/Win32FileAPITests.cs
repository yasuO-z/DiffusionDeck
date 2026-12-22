using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class Win32FileAPITests
{
    [Fact]
    public void FileOperationFlags_HaveExpectedBitmaskValues()
    {
        Assert.Equal(0x0004, (ushort)Win32FileAPI.FileOperationFlags.FOF_SILENT);
        Assert.Equal(0x0010, (ushort)Win32FileAPI.FileOperationFlags.FOF_NOCONFIRMATION);
        Assert.Equal(0x0040, (ushort)Win32FileAPI.FileOperationFlags.FOF_ALLOWUNDO);
        Assert.Equal(0x0100, (ushort)Win32FileAPI.FileOperationFlags.FOF_SIMPLEPROGRESS);
        Assert.Equal(0x0400, (ushort)Win32FileAPI.FileOperationFlags.FOF_NOERRORUI);
        Assert.Equal(0x4000, (ushort)Win32FileAPI.FileOperationFlags.FOF_WANTNUKEWARNING);
    }

    [Fact]
    public void FileOperationType_HasExpectedValues()
    {
        Assert.Equal(0x0001u, (uint)Win32FileAPI.FileOperationType.FO_MOVE);
        Assert.Equal(0x0002u, (uint)Win32FileAPI.FileOperationType.FO_COPY);
        Assert.Equal(0x0003u, (uint)Win32FileAPI.FileOperationType.FO_DELETE);
        Assert.Equal(0x0004u, (uint)Win32FileAPI.FileOperationType.FO_RENAME);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/nonexistent/path/file.png")]
    public void NonWindows_Operations_CatchDllNotFoundAndReturnFalse(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.False(Win32FileAPI.Recycle(path));
        Assert.False(Win32FileAPI.Recycle(path, Win32FileAPI.FileOperationFlags.FOF_SILENT));
        Assert.False(Win32FileAPI.MoveToRecycleBin(path));
        Assert.False(Win32FileAPI.DeleteCompletelySilent(path));
    }
}
