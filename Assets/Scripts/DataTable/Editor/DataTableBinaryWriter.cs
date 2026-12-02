using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// DataTable Binary 파일을 만든다. 포맷은 런타임의 DataTableReader 주석 참고.
/// </summary>
public static class DataTableBinaryWriter
{
    /// <summary>
    /// target용 필드만 골라 Binary 데이터를 만든다. rows의 각 값은 definition.Fields 순서이다.
    /// </summary>
    public static byte[] Write(DataTableDefinition definition, DataTableTarget target, List<object[]> rows)
    {
        List<int> fieldIndices = new List<int>();
        for (int i = 0; i < definition.Fields.Count; i++)
        {
            if (definition.Fields[i].IsIncluded(target))
                fieldIndices.Add(i);
        }

        using (MemoryStream stream = new MemoryStream())
        {
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(DataTableReader.Magic);
                writer.Write(DataTableReader.FormatVersion);
                writer.Write(definition.ComputeSchemaHash(target));
                writer.Write(rows.Count);

                foreach (object[] row in rows)
                {
                    foreach (int index in fieldIndices)
                    {
                        DataTableFieldType type = definition.Fields[index].Type;
                        WriteValue(writer, type, type.Rank, row[index]);
                    }
                }
            }

            return stream.ToArray();
        }
    }

    private static void WriteValue(BinaryWriter writer, DataTableFieldType type, int rank, object value)
    {
        if (rank > 0)
        {
            object[] array = (object[])value;
            writer.Write(array.Length);
            foreach (object element in array)
                WriteValue(writer, type, rank - 1, element);
            return;
        }

        switch (type.BaseType)
        {
            case DataTableBaseType.Byte:
                writer.Write((byte)value);
                break;
            case DataTableBaseType.Short:
                writer.Write((short)value);
                break;
            case DataTableBaseType.Int:
                writer.Write((int)value);
                break;
            case DataTableBaseType.Long:
                writer.Write((long)value);
                break;
            case DataTableBaseType.Float:
                writer.Write((float)value);
                break;
            case DataTableBaseType.Double:
                writer.Write((double)value);
                break;
            case DataTableBaseType.Bool:
                writer.Write((bool)value);
                break;
            case DataTableBaseType.String:
                writer.Write((string)value);
                break;
            case DataTableBaseType.Enum:
            case DataTableBaseType.GenEnum:
                writer.Write(Convert.ToInt64(value));
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }
}
