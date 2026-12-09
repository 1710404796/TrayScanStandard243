using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LinxUniverse.Auth;
using MediatR;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TrayScanStandard.Data;
using TrayScanStandard.Data.Models;
using TrayScanStandard.Mediator.Commands;
using TrayScanStandard.Service;

namespace TrayScanStandard.Mediator.Handlers
{
    /// <summary>
    /// 操作日志命令处理程序
    /// </summary>
    /// <param name="logger"></param>
    /// <param name="authenticationStateProvider"></param>
    internal class OperationLogCommandHandler(
        ILogger<OperationLogCommand> logger,
        LinxAuthenticationStateProvider authenticationStateProvider,
        OperationLogStore operationLogStore,
        LinxContext context) : IRequestHandler<OperationLogCommand>
    {
        public async Task Handle(OperationLogCommand request, CancellationToken cancellationToken)
        {
            var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
            var isAuthenticated = user?.Identity?.IsAuthenticated ?? false;
            var operatorName = isAuthenticated
                ? $"{user!.GetUserName()} ({user.GetUserRole()})"
                : "Unknown";

            try
            {
                context.OperationLogs.Add(new OperationLogRecord
                {
                    Timestamp = DateTime.Now,
                    Operator = operatorName,
                    Action = request.Message
                });
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "操作日志持久化失败.");
            }

            operationLogStore.Add(operatorName, request.Message);

            if (isAuthenticated)
            {
                logger.LogInformation($"Operator: {operatorName} Log: {request.Message}");
            }
            else
            {
                logger.LogWarning($"操作员：未知日志: {request.Message}");
            }
        }
    }
}
