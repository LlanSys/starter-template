using ST.Domain.Features.Shared.Contracts;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Payments.Dtos;

using System.Linq.Expressions;
using ST.SharedKernel.Extensions;
using MediatR;
using ST.Domain.Features.Shared.Payments.Entities;
using System.Collections.ObjectModel;

namespace ST.Application.Features.Shared.Payments.QueryHandlers;

internal sealed class GetPaymentHistoryHandler(ISharedUnitOfWork sharedUnitOfWork)
    : IRequestHandler<GetPaymentHistoryQuery, AppResponse<PagedResponse<PaymentHistoryItemResponse, Guid>>>
{
    public async Task<AppResponse<PagedResponse<PaymentHistoryItemResponse, Guid>>> Handle(
        GetPaymentHistoryQuery request,
        CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, 50);
        var repository = sharedUnitOfWork.PaymentRecordRepository;

        Expression<Func<PaymentRecord, bool>> filterExpression = record =>
            (string.IsNullOrWhiteSpace(request.Provider) || record.Provider == request.Provider) &&
            (!request.ExactAmount.HasValue || record.Amount.Amount == request.ExactAmount.Value) &&
            (!request.MinAmount.HasValue || record.Amount.Amount >= request.MinAmount.Value) &&
            (!request.MaxAmount.HasValue || record.Amount.Amount <= request.MaxAmount.Value) &&
            (!request.StartDate.HasValue || record.CreatedAt >= request.StartDate.Value) &&
            (!request.EndDate.HasValue || record.CreatedAt <= request.EndDate.Value) &&
            (!request.Status.HasValue || record.Status == request.Status.Value);

        // Search ignores case on every provider; a plain Contains follows the column collation and misses rows on case-sensitive providers.
        IQueryable<PaymentRecord> ApplyFilters(IQueryable<PaymentRecord> query)
        {
            query = query.Where(filterExpression);

            return string.IsNullOrWhiteSpace(request.SearchTerm)
                ? query
                : repository.WhereAnyContains(query, request.SearchTerm, record => record.CustomerReference, record => record.ProviderReference);
        }

        var totalCount = await repository.CountAsync(ApplyFilters, cancellationToken).ConfigureAwait(false);

        var cursorRecord = request.Cursor.HasValue
            ? await repository.FindByIdAsync(request.Cursor.Value, cancellationToken).ConfigureAwait(false)
            : null;

        var records = await repository.ListAsync(
            query =>
            {
                var q = ApplyFilters(query)
                             .OrderByDescending(record => record.CreatedAt)
                             .ThenByDescending(record => record.Id);

                if (cursorRecord != null)
                {
                    q = (IOrderedQueryable<PaymentRecord>)q.Where(record =>
                        record.CreatedAt < cursorRecord.CreatedAt ||
                        (record.CreatedAt == cursorRecord.CreatedAt && record.Id.CompareTo(cursorRecord.Id) < 0));
                }

                return q.Take(pageSize + 1);
            },
            cancellationToken).ConfigureAwait(false);

        var hasNextPage = records.Count > pageSize;
        if (hasNextPage)
        {
            records.RemoveAt(records.Count - 1);
        }

        var items = records
            .Select(record => new PaymentHistoryItemResponse(
                record.Id,
                record.CustomerReference,
                record.Provider,
                record.Amount.Amount,
                record.Amount.Currency,
                record.Description,
                record.Status.ToString(),
                record.CheckoutUrl ?? string.Empty,
                record.CreatedAt,
                record.UpdatedAt))
            .ToArray();

        var isFirstPage = !request.Cursor.HasValue;
        var nextCursor = hasNextPage ? records[^1].Id : (Guid?)null;

        var response = new PagedResponse<PaymentHistoryItemResponse, Guid>(
            new Collection<PaymentHistoryItemResponse>(items),
            totalCount,
            1,
            pageSize,
            isFirstPage,
            nextCursor ?? Guid.Empty);

        return AppResponses.Success(response);
    }
}
