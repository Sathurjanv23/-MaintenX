using MaintenX.Api.Application.Authorization;
using MaintenX.Api.Application.MaintenanceSchedules;
using MaintenX.Api.Application.Notifications;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using MaintenX.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMaintenXPersistence(builder.Configuration);
builder.Services.AddMaintenXTenancy();
builder.Services.AddMaintenXAuthorization();
builder.Services.AddWorkOrdersModule();
builder.Services.AddMaintenanceSchedulesCore();
builder.Services.AddNotificationsCore();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
