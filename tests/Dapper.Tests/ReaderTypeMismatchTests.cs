using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using Xunit;

namespace Dapper.Tests;

/// <summary>
/// Reads one column whose database type differs from the member type, with and without <c>useGetFieldValue</c>.
/// The mock reader counts <see cref="DbDataReader.GetFieldValue{T}(int)"/> and the typed integer getters, so each test can
/// check which read path was emitted, not only the value it produced.
/// </summary>
public class ReaderTypeMismatchTests
{
    public class Row<T>
    {
        public T X { get; set; } = default!;
    }

    public enum SevenEnum : int
    {
        Seven = 7,
    }

    private sealed class CountingReader : TypeMappingRegressionTests.SingleRowDataReader
    {
        public int GetFieldValueCalls { get; private set; }

        public int TypedReads { get; private set; }

        public CountingReader(string[] names, Type[] types, object[] values)
            : base(names, types, values)
        {
        }

        public override T GetFieldValue<T>(int ordinal)
        {
            GetFieldValueCalls++;
            return base.GetFieldValue<T>(ordinal);
        }

        public override byte GetByte(int ordinal)
        {
            TypedReads++;
            return base.GetByte(ordinal);
        }

        public override short GetInt16(int ordinal)
        {
            TypedReads++;
            return base.GetInt16(ordinal);
        }

        public override int GetInt32(int ordinal)
        {
            TypedReads++;
            return base.GetInt32(ordinal);
        }

        public override long GetInt64(int ordinal)
        {
            TypedReads++;
            return base.GetInt64(ordinal);
        }
    }

    private sealed class FixedSByteHandler : SqlMapper.ITypeHandler
    {
        public void SetValue(IDbDataParameter parameter, object value)
        {
        }

        public object? Parse(Type destinationType, object value) => (sbyte)42;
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

    private static (object? Value, int GetFieldValueCalls, int TypedReads) ReadMemberOfType(Type memberType, Type columnType, object value)
    {
        var rowType = typeof(Row<>).MakeGenericType(memberType);
        var reader = new CountingReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser(rowType);
        reader.Read();
        return (rowType.GetProperty(nameof(Row<int>.X))!.GetValue(parser(reader)), reader.GetFieldValueCalls, reader.TypedReads);
    }

    private static (T Value, int GetFieldValueCalls) ReadSingleValue<T>(Type columnType, object value)
    {
        var reader = new CountingReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser<T>();
        reader.Read();
        return (parser(reader), reader.GetFieldValueCalls);
    }

    private static object ReadSingleValueOfType(Type memberType, Type columnType, object value)
    {
        var reader = new CountingReader(["X"], [columnType], [value]);
        var parser = reader.GetRowParser(memberType);
        reader.Read();
        return parser(reader);
    }

    /// <summary>
    /// Every integer column type into every integer member type, other than the same type.
    /// </summary>
    public static IEnumerable<object[]> IntegralPairs()
    {
        Type[] columns = [typeof(byte), typeof(short), typeof(int), typeof(long)];
        Type[] members = [typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong)];
        foreach (var column in columns)
        {
            foreach (var member in members)
            {
                if (column != member)
                {
                    yield return [column, member];
                }
            }
        }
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

    [Theory]
    [MemberData(nameof(IntegralPairs))]
    public void IntegralWidening_UsesTypedReadWithoutGetFieldValue(Type columnType, Type memberType)
    {
        var (value, calls, typedReads) = ReadMemberOfType(memberType, columnType, Convert.ChangeType(7, columnType));

        Assert.Equal(Convert.ChangeType(7, memberType), value);
        Assert.Equal(0, calls);
        Assert.Equal(1, typedReads);
    }

    [Theory]
    [MemberData(nameof(IntegralPairs))]
    public void IntegralWidening_NullableMember_UsesTypedRead(Type columnType, Type memberType)
    {
        var (value, calls, typedReads) = ReadMemberOfType(typeof(Nullable<>).MakeGenericType(memberType), columnType, Convert.ChangeType(7, columnType));

        Assert.Equal(Convert.ChangeType(7, memberType), value);
        Assert.Equal(0, calls);
        Assert.Equal(1, typedReads);
    }

    [Theory]
    [MemberData(nameof(IntegralPairs))]
    public void IntegralWidening_NullableMember_DbNullSkipsTypedRead(Type columnType, Type memberType)
    {
        var (value, calls, typedReads) = ReadMemberOfType(typeof(Nullable<>).MakeGenericType(memberType), columnType, DBNull.Value);

        Assert.Null(value);
        Assert.Equal(0, calls);
        Assert.Equal(0, typedReads);
    }

    [Fact]
    public void IntegralWidening_FlagOn_ForLongAndIntMembers_NeverCallsGetFieldValue()
    {
        (Type Member, DbType DbType)[] members = [(typeof(long), DbType.Int64), (typeof(int), DbType.Int32)];
        Type[] columns = [typeof(byte), typeof(short), typeof(int), typeof(long)];
        foreach (var (member, dbType) in members)
        {
            foreach (var column in columns)
            {
                if (column == member)
                {
                    continue;
                }

                using var _ = new TypeMapScope(member, dbType, useGetFieldValue: true);
                var (value, calls, typedReads) = ReadMemberOfType(member, column, Convert.ChangeType(7, column));

                Assert.Equal(Convert.ChangeType(7, member), value);
                Assert.Equal(0, calls);
                Assert.Equal(1, typedReads);
            }
        }
    }

    [Theory]
    [InlineData(typeof(int), -1L, typeof(uint))]
    [InlineData(typeof(long), 70000L, typeof(short))]
    [InlineData(typeof(byte), 200L, typeof(sbyte))]
    [InlineData(typeof(short), -1L, typeof(ulong))]
    [InlineData(typeof(long), -1L, typeof(ulong))]
    [InlineData(typeof(int), 300L, typeof(byte))]
    [InlineData(typeof(int), 70000L, typeof(ushort))]
    [InlineData(typeof(long), 4294967296L, typeof(int))]
    public void IntegralNarrowing_OutOfRange_ThrowsOverflow(Type columnType, long value, Type memberType)
    {
        var ex = Assert.Throws<DataException>(() => ReadMemberOfType(memberType, columnType, Convert.ChangeType(value, columnType)));

        Assert.IsType<OverflowException>(ex.InnerException);
    }

    [Fact]
    public void IntegralWidening_WithTypeHandler_UsesHandler()
    {
        SqlMapper.AddTypeHandler(typeof(sbyte), new FixedSByteHandler());
        try
        {
            var (value, calls, typedReads) = ReadMemberOfType(typeof(sbyte), typeof(long), 7L);

            Assert.Equal((object)(sbyte)42, value);
            Assert.Equal(0, calls);
            Assert.Equal(0, typedReads);
        }
        finally
        {
            SqlMapper.AddTypeHandler(typeof(sbyte), null!);
        }
    }

    [Fact]
    public void IntegralWidening_EnumMember_KeepsExistingConversion()
    {
        var (value, calls, typedReads) = ReadMemberOfType(typeof(SevenEnum), typeof(long), 7L);

        Assert.Equal(SevenEnum.Seven, value);
        Assert.Equal(0, calls);
        Assert.Equal(0, typedReads);
    }

    [Theory]
    [MemberData(nameof(IntegralPairs))]
    public void IntegralWidening_SingleValue_ConvertsValue(Type columnType, Type memberType)
    {
        var value = ReadSingleValueOfType(memberType, columnType, Convert.ChangeType(7, columnType));

        Assert.Equal(Convert.ChangeType(7, memberType), value);
    }

    [Theory]
    [MemberData(nameof(IntegralPairs))]
    public void IntegralWidening_SingleValue_NullableMember_ReturnsNullForDbNull(Type columnType, Type memberType)
    {
        var value = ReadSingleValueOfType(typeof(Nullable<>).MakeGenericType(memberType), columnType, DBNull.Value);

        Assert.Null(value);
    }

    [Fact]
    public void IntegralWidening_SingleValue_FlagOn_ReadsWithoutGetFieldValue()
    {
        using var _ = new TypeMapScope(typeof(long), DbType.Int64, useGetFieldValue: true);

        var (value, calls) = ReadSingleValue<long>(typeof(short), (short)7);

        Assert.Equal(7L, value);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void IntegralNarrowing_SingleValue_OutOfRange_Throws()
    {
        var reader = new CountingReader(["X"], [typeof(long)], [70000L]);
        var parser = reader.GetRowParser(typeof(short));
        reader.Read();

        Assert.Throws<OverflowException>(() => parser(reader));
    }
    [Fact]
    public void IntegralWidening_SingleValue_DbNullForNonNullableMember_ReturnsNull()
    {
        // without a nullable member, GetRowParser passes DBNull to the value deserializer, which must return null as GetValue does
        var reader = new CountingReader(["X"], [typeof(short)], [DBNull.Value]);
        var parser = reader.GetRowParser(typeof(long));
        reader.Read();

        Assert.Null(parser(reader));
    }
}