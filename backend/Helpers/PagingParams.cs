using System;

namespace Khanara.API.Helpers;

public class PagingParams
{
    private const int MaxPageSize = 50;
    private const int MaxPageNumber = 1_000_000;
    private int _pageNumber = 1;

    // Zero or negative values would become a negative OFFSET/LIMIT, which PostgreSQL rejects
    public int PageNumber
    {
        get => _pageNumber;
        set => _pageNumber = Math.Clamp(value, 1, MaxPageNumber);
    }
    private int _pageSize = 10;
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = Math.Clamp(value, 1, MaxPageSize);
    }

}