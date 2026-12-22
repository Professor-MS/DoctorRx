using System.IO;

namespace DoctorRx.Application.Interfaces;

public interface IAppPaths
{
    string BaseDirectory { get; }
    string DataDirectory { get; }
    string DatabasePath { get; }
    string BackupsDirectory { get; }
    string AutoBackupsDirectory { get; }
    string SafetyBackupsDirectory { get; }
    string LogsDirectory { get; }
    string AssetsDirectory { get; }
    string SharedDirectory => Path.Combine(BaseDirectory, "Shared");
}
