using System;
using System.Data;
using System.Data.Common;
using Xunit;

namespace Dapper.Tests;

/// <summary>
/// Reads one column whose database type differs from the member type, with and without <c>useGetFieldValue</c>.
/// The mock reader counts <see cref="DbDataReader.GetFieldValue{T}(int)"/> calls, so each test can check which read path
/// was emitted, not only the value it produced.
/// </summary>
public class ReaderTypeMismatchTests
{
    public class Row<T>
    {
        public T X { get; set; } = default!;
    }

    private sealed class CountingReader : TypeMappingRegressionTests.SingleRowDataReader
    {
        public int GetFieldValueCalls { get; private set; }

        public CountingReader(string[] names, Type[] types, object[] values)
            : base(names, types, values)
        {
        }

        public override T GetFieldValue<T>(int ordinal)
        {
            GetFieldValueCalls++;
            return base.GetFieldValue<T>(ordinal);
        }
    }

    /// <summary>
    /// Sets <c>useGetFieldValue</c> for a type and restores the default mapping when disposed.
    /// </summary>
    private sealed class TypeMapScope : IDisposable
    {
        private readonly Type _type;
        private readonly DbType _dbType;

        public TypeMapScope(Type type, DbType dbType, bool useGetFieldValue)
        {
            _type = type;
            _dbType = dbType;
            SqlMapper.AddTypeMap(type, dbType, useGetFieldValue);
        }

        public void Dispose() => SqlMapper.AddTypeMap(_type, _dbType, useGetFieldValue: false);
    }

    private static (T Value, int GetFieldValueCalls) ReadMember<T>(Type columnType, object value)
    {
        var reader = new CountingReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser<Row<T>>();
        reader.Read();
        return (parser(reader).X, reader.GetFieldValueCalls);
    }

    private static (T Value, int GetFieldValueCalls) ReadSingleValue<T>(Type columnType, object value)
    {
        var reader = new CountingReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser<T>();
        reader.Read();
        return (parser(reader), reader.GetFieldValueCalls);
    }

    [Fact]
    public void ExactMatch_FlagOn_UsesGetFieldValue()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadMember<long>(typeof(long), 7L);

        Assert.Equal(7L, value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Widening_FlagOn_ReadsWithoutGetFieldValue()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadMember<long>(typeof(short), (short)7);

        Assert.Equal(7L, value);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Widening_FlagOn_NullableMember_ReturnsNullForDbNull()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadMember<long?>(typeof(short), DBNull.Value);

        Assert.Null(value);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Widening_FlagOn_NullableMember_ReadsValue()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadMember<long?>(typeof(short), (short)7);

        Assert.Equal(7L, value);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void SingleValue_ExactMatch_FlagOn_UsesGetFieldValue()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadSingleValue<long>(typeof(long), 7L);

        Assert.Equal(7L, value);
        Assert.Equal(1, calls);
    }
}
