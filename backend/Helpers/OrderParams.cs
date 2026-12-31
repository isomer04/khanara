using Khanara.API.Entities;

namespace Khanara.API.Helpers;

public class OrderParams
{
    private const int MaxPageSize = 50;
    private int _pageSize = 10;

    private const int MaxPageNumber = 1_000_000;
    private int _pageNumber = 1;

    // Zero or negative values would become a negative OFFSET/LIMIT, which PostgreSQL rejects
    public int PageNumber
    {
        get => _pageNumber;
        set => _pageNumber = Math.Clamp(value, 1, MaxPageNumber);
    }
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = Math.Clamp(value, 1, MaxPageSize);
    }
    public OrderStatus? Status { get; set; }
}
