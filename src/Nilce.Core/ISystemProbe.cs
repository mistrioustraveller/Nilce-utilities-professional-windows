using Nilce.Core.Models;

namespace Nilce.Core;

/// <summary>Reads real system information. Implemented for Windows in Nilce.Windows.</summary>
public interface ISystemProbe
{
    MachineInfo GetMachineInfo();
    LiveMetrics SampleLive();
    Task<SystemStatus> ReadStatusAsync(CancellationToken cancellationToken);
}
