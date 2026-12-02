using CertTrack.Application.Audit;
using CertTrack.Application.Certifications;
using CertTrack.Application.Compliance;
using CertTrack.Application.Departments;
using CertTrack.Application.Employees;
using CertTrack.Application.Records;
using CertTrack.Application.Roles;
using Microsoft.Extensions.DependencyInjection;

namespace CertTrack.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ComplianceAssessor>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<CertificationService>();
        services.AddScoped<RoleService>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<RecordService>();
        services.AddScoped<ComplianceService>();
        services.AddScoped<ComplianceRunService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
