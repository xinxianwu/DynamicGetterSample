using System.Collections.Frozen;
using System.Linq.Expressions;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Order;
using DynamicGetterSample.Models;

namespace DynamicGetterSample.Benchmarks;

[SimpleJob(RuntimeMoniker.Net10_0, warmupCount: 3, iterationCount: 5)]
[MemoryDiagnoser]
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[RankColumn]
public class DynamicGetterBenchmark
{
    private Product _product = null!;

    // 預先快取 PropertyInfo，模擬實務上只查一次的情境
    private static readonly Dictionary<string, PropertyInfo> _cachedProperties =
        typeof(Product)
            .GetProperties()
            .ToDictionary(p => p.Name, p => p);

    // 在 Setup 階段將每個 property 的 getter 編譯成強型別委派
    // Expression Tree 編譯後等同直接呼叫 getter，省去 PropertyInfo.GetValue 的反射開銷
    private static readonly Dictionary<string, Func<Product, object?>> _compiledGetters =
        typeof(Product)
            .GetProperties()
            .ToDictionary(
                p => p.Name,
                p =>
                {
                    var param = Expression.Parameter(typeof(Product), "obj");
                    var body  = Expression.Convert(Expression.Property(param, p), typeof(object));
                    return Expression.Lambda<Func<Product, object?>>(body, param).Compile();
                });

    // 同上，但改用 FrozenDictionary：建立後不可變，內部依 key 分佈做靜態雜湊，查找更快
    private static readonly FrozenDictionary<string, Func<Product, object?>> _frozenGetters =
        _compiledGetters.ToFrozenDictionary();

    [Params("Price")]
    public string FieldName { get; set; } = "Price";

    [GlobalSetup]
    public void Setup()
    {
        _product = new Product
        {
            Id = 1,
            Name = "Sample Product",
            Price = 99.99m,
            Stock = 100,
            Category = "Electronics",
            CreatedAt = DateTime.UtcNow,
            IsActive = true,
            Rating = 4.5
        };
    }

    /// <summary>
    /// 用 switch/case 依字串欄位名稱取得屬性值
    /// </summary>
    [Benchmark(Baseline = true)]
    public object? SwitchCase()
    {
        return FieldName switch
        {
            "Id"        => _product.Id,
            "Name"      => _product.Name,
            "Price"     => _product.Price,
            "Stock"     => _product.Stock,
            "Category"  => _product.Category,
            "CreatedAt" => _product.CreatedAt,
            "IsActive"  => _product.IsActive,
            "Rating"    => _product.Rating,
            _           => null
        };
    }

    /// <summary>
    /// 每次都重新呼叫 GetProperty，模擬未快取的 Reflection
    /// </summary>
    [Benchmark]
    public object? ReflectionNoCache()
    {
        return typeof(Product).GetProperty(FieldName)?.GetValue(_product);
    }

    /// <summary>
    /// 使用預先快取的 PropertyInfo，模擬已快取的 Reflection
    /// </summary>
    [Benchmark]
    public object? ReflectionCached()
    {
        return _cachedProperties.TryGetValue(FieldName, out var prop)
            ? prop.GetValue(_product)
            : null;
    }

    /// <summary>
    /// 在 Setup 時用 Expression Tree 將 getter 編譯成委派並快取，
    /// 呼叫時直接 invoke delegate，不再走反射路徑
    /// </summary>
    [Benchmark]
    public object? CompiledDelegate()
    {
        return _compiledGetters.TryGetValue(FieldName, out var getter)
            ? getter(_product)
            : null;
    }

    /// <summary>
    /// 同 CompiledDelegate，但 dictionary 改用 FrozenDictionary，
    /// 測試不可變靜態雜湊對查找速度是否有改善
    /// </summary>
    [Benchmark]
    public object? CompiledDelegateFrozen()
    {
        return _frozenGetters.TryGetValue(FieldName, out var getter)
            ? getter(_product)
            : null;
    }
}
