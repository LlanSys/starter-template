using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using System;
using System.Collections.Generic;
using System.Text;

namespace ST.Application.Features.IAM.Users.Commands;


public record VerifyEmailOtpCommand(VerifyEmailOtpRequest Request) : IRequest<AppResponse<VerifyEmailOtpResponse>>, INoCacheInvalidation;
