using ManagerStudentCaltholic.Models.ViewModels;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IContainerRamMonitoringService
    {
        Task<ContainerRamSummaryDto> GetContainerRamSummaryAsync(CancellationToken cancellationToken = default);
    }
}
