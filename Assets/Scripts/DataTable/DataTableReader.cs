using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// DataTable Binary 파일을 읽는다. 생성된 DataTable class와 DataTableManager가 사용한다.
/// 추후 서버와 공유할 수 있도록 UnityEngine에 의존하지 않는다.
/// Binary 구성 : [Magic(uint)] [FormatVersion(int)] [SchemaHash(uint)] [행 수(int)] [행 데이터...]
/// - string : BinaryWriter.Write(string) 형식 (길이 + UTF-8)
/// - 배열   : 길이(int) + 원소들
/// string과 배열은 null이 없다. (빈 셀은 빈 문자열, 빈 배열)
/// - enum   : long
/// 쓰는 쪽은 Editor의 DataTableBinaryWriter.
/// </summary>
public sealed class DataTableReader : IDisposable
{
    /// <summary>
    /// 파일 식별값. ("DTBL")
    /// </summary>
    public const uint Magic = 0x4C425444;

    /// <summary>
    /// Binary 포맷 버전. 포맷 자체가 바뀌면 올린다.
    /// </summary>
    public const int FormatVersion = 2;

    private readonly BinaryReader _reader;

    public DataTableReader(byte[] bytes)
    {
        if (bytes == null)
            throw new ArgumentNullException(nameof(bytes));

        _reader = new BinaryReader(new MemoryStream(bytes, false), Encoding.UTF8);
    }

    /// <summary>
    /// 헤더를 읽고 검증한 뒤 행 수를 반환한다.
    /// Magic, 포맷 버전, 스키마 해시 중 하나라도 다르면 InvalidDataException을 던진다.
    /// </summary>
    public int ReadHeader(uint schemaHash)
    {
        uint magic = _reader.ReadUInt32();
        if (magic != Magic)
            throw new InvalidDataException("DataTable Binary 파일이 아닙니다.");

        int version = _reader.ReadInt32();
        if (version != FormatVersion)
            throw new InvalidDataException(string.Format("Binary 포맷 버전이 다릅니다. (파일: {0}, 코드: {1})", version, FormatVersion));

        uint hash = _reader.ReadUInt32();
        if (hash != schemaHash)
            throw new InvalidDataException(string.Format("스키마 해시가 다릅니다. 코드와 데이터를 다시 생성하세요. (파일: 0x{0:X8}, 코드: 0x{1:X8})", hash, schemaHash));

        int count = _reader.ReadInt32();
        if (count < 0)
            throw new InvalidDataException(string.Format("행 수가 잘못되었습니다. ({0})", count));

        return count;
    }

    /// <summary>
    /// 모든 행을 읽은 뒤 호출한다. 읽지 않은 데이터가 남아 있으면 InvalidDataException을 던진다.
    /// </summary>
    public void EnsureEnd()
    {
        Stream stream = _reader.BaseStream;
        if (stream.Position != stream.Length)
            throw new InvalidDataException("Binary 데이터 끝에 읽지 않은 데이터가 남아 있습니다.");
    }

    /// <summary>
    /// byte 값을 읽는다.
    /// </summary>
    public byte ReadByte()
    {
        return _reader.ReadByte();
    }

    /// <summary>
    /// short 값을 읽는다.
    /// </summary>
    public short ReadInt16()
    {
        return _reader.ReadInt16();
    }

    /// <summary>
    /// int 값을 읽는다.
    /// </summary>
    public int ReadInt32()
    {
        return _reader.ReadInt32();
    }

    /// <summary>
    /// long 값을 읽는다. enum 값도 long으로 기록되어 있다.
    /// </summary>
    public long ReadInt64()
    {
        return _reader.ReadInt64();
    }

    /// <summary>
    /// float 값을 읽는다.
    /// </summary>
    public float ReadSingle()
    {
        return _reader.ReadSingle();
    }

    /// <summary>
    /// double 값을 읽는다.
    /// </summary>
    public double ReadDouble()
    {
        return _reader.ReadDouble();
    }

    /// <summary>
    /// bool 값을 읽는다.
    /// </summary>
    public bool ReadBoolean()
    {
        return _reader.ReadBoolean();
    }

    /// <summary>
    /// string 값을 읽는다. 빈 셀로 저장된 값이면 빈 문자열.
    /// </summary>
    public string ReadString()
    {
        return _reader.ReadString();
    }

    /// <summary>
    /// 배열을 읽는다. 원소는 readElement로 읽는다. 빈 셀로 저장된 값이면 빈 배열.
    /// 다차원(jagged) 배열은 readElement 안에서 다시 ReadArray를 호출한다.
    /// </summary>
    public T[] ReadArray<T>(Func<DataTableReader, T> readElement)
    {
        int length = _reader.ReadInt32();
        if (length < 0)
            throw new InvalidDataException(string.Format("배열 길이가 잘못되었습니다. ({0})", length));

        if (length == 0)
            return Array.Empty<T>();

        T[] array = new T[length];
        for (int i = 0; i < length; i++)
            array[i] = readElement(this);

        return array;
    }

    /// <summary>
    /// Binary 전체를 읽어 List로 반환한다. (Key 필드가 없는 테이블)
    /// 헤더가 맞지 않거나 데이터가 잘못되면 예외를 던진다.
    /// </summary>
    public static List<T> ReadList<T>(byte[] bytes) where T : IDataTableRow, new()
    {
        using (DataTableReader reader = new DataTableReader(bytes))
        {
            int count = reader.ReadHeader(new T().SchemaHash);
            List<T> result = new List<T>(count);
            for (int i = 0; i < count; i++)
                result.Add(reader.ReadRow<T>());

            reader.EnsureEnd();
            return result;
        }
    }

    /// <summary>
    /// Binary 전체를 읽어 getKey로 얻은 값을 Key로 하는 Dictionary로 반환한다. (Key 필드가 있는 테이블)
    /// 헤더가 맞지 않거나 데이터가 잘못되었거나 Key가 중복되면 예외를 던진다.
    /// </summary>
    public static Dictionary<TKey, T> ReadDictionary<TKey, T>(byte[] bytes, Func<T, TKey> getKey) where T : IDataTableRow, new()
    {
        using (DataTableReader reader = new DataTableReader(bytes))
        {
            int count = reader.ReadHeader(new T().SchemaHash);
            Dictionary<TKey, T> result = new Dictionary<TKey, T>(count);
            for (int i = 0; i < count; i++)
            {
                T row = reader.ReadRow<T>();
                result.Add(getKey(row), row);
            }

            reader.EnsureEnd();
            return result;
        }
    }

    private T ReadRow<T>() where T : IDataTableRow, new()
    {
        T row = new T();
        row.Read(this);
        return row;
    }

    public void Dispose()
    {
        _reader.Dispose();
    }
}
