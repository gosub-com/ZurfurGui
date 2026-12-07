namespace ZurfurGui.Workers;

/// <summary>
/// Converts worker arguments and results to and from bytes for runtimes that can't share memory
/// (browser web workers).  Supports primitives, strings, enums, one dimensional arrays, lists, and
/// dictionaries of supported types.  The source generator rejects other types, so the final throw
/// is only a safety net.
/// </summary>
internal static class WorkerCodec
{
    public static void Write<T>(BinaryWriter writer, T value)
        => WriteObject(writer, typeof(T), value);

    public static T Read<T>(BinaryReader reader)
        => (T)ReadObject(reader, typeof(T))!;

    static void WriteObject(BinaryWriter w, Type type, object? value)
    {
        if (type == typeof(bool)) w.Write((bool)value!);
        else if (type == typeof(byte)) w.Write((byte)value!);
        else if (type == typeof(sbyte)) w.Write((sbyte)value!);
        else if (type == typeof(short)) w.Write((short)value!);
        else if (type == typeof(ushort)) w.Write((ushort)value!);
        else if (type == typeof(int)) w.Write((int)value!);
        else if (type == typeof(uint)) w.Write((uint)value!);
        else if (type == typeof(long)) w.Write((long)value!);
        else if (type == typeof(ulong)) w.Write((ulong)value!);
        else if (type == typeof(float)) w.Write((float)value!);
        else if (type == typeof(double)) w.Write((double)value!);
        else if (type == typeof(char)) w.Write((char)value!);
        else if (type.IsEnum) w.Write(Convert.ToInt64(value));
        else if (type == typeof(string))
        {
            w.Write(value != null);
            if (value != null)
                w.Write((string)value);
        }
        else if (type == typeof(byte[]))
        {
            w.Write(value != null);
            if (value != null)
            {
                var bytes = (byte[])value;
                w.Write(bytes.Length);
                w.Write(bytes);
            }
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            w.Write(value != null);
            if (value != null)
            {
                var list = (System.Collections.IList)value;
                var elementType = type.GetGenericArguments()[0];
                w.Write(list.Count);
                foreach (var item in list)
                    WriteObject(w, elementType, item);
            }
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            w.Write(value != null);
            if (value != null)
            {
                var dictionary = (System.Collections.IDictionary)value;
                var types = type.GetGenericArguments();
                w.Write(dictionary.Count);
                foreach (System.Collections.DictionaryEntry entry in dictionary)
                {
                    WriteObject(w, types[0], entry.Key);
                    WriteObject(w, types[1], entry.Value);
                }
            }
        }
        else if (type.IsArray && type.GetArrayRank() == 1)
        {
            w.Write(value != null);
            if (value != null)
            {
                var array = (Array)value;
                var elementType = type.GetElementType()!;
                w.Write(array.Length);
                for (int i = 0; i < array.Length; i++)
                    WriteObject(w, elementType, array.GetValue(i));
            }
        }
        else
            throw new NotSupportedException($"Worker type '{type}' is not supported");
    }

    static object? ReadObject(BinaryReader r, Type type)
    {
        if (type == typeof(bool)) return r.ReadBoolean();
        if (type == typeof(byte)) return r.ReadByte();
        if (type == typeof(sbyte)) return r.ReadSByte();
        if (type == typeof(short)) return r.ReadInt16();
        if (type == typeof(ushort)) return r.ReadUInt16();
        if (type == typeof(int)) return r.ReadInt32();
        if (type == typeof(uint)) return r.ReadUInt32();
        if (type == typeof(long)) return r.ReadInt64();
        if (type == typeof(ulong)) return r.ReadUInt64();
        if (type == typeof(float)) return r.ReadSingle();
        if (type == typeof(double)) return r.ReadDouble();
        if (type == typeof(char)) return r.ReadChar();
        if (type.IsEnum) return Enum.ToObject(type, r.ReadInt64());
        if (type == typeof(string))
            return r.ReadBoolean() ? r.ReadString() : null;
        if (type == typeof(byte[]))
            return r.ReadBoolean() ? r.ReadBytes(r.ReadInt32()) : null;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (!r.ReadBoolean())
                return null;
            var elementType = type.GetGenericArguments()[0];
            var list = (System.Collections.IList)Activator.CreateInstance(type)!;
            var count = ReadCollectionCount(r);
            for (int i = 0; i < count; i++)
                list.Add(ReadObject(r, elementType));
            return list;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            if (!r.ReadBoolean())
                return null;
            var types = type.GetGenericArguments();
            var dictionary = (System.Collections.IDictionary)Activator.CreateInstance(type)!;
            var count = ReadCollectionCount(r);
            for (int i = 0; i < count; i++)
            {
                var key = ReadObject(r, types[0]);
                var value = ReadObject(r, types[1]);
                dictionary.Add(key!, value);
            }
            return dictionary;
        }
        if (type.IsArray && type.GetArrayRank() == 1)
        {
            if (!r.ReadBoolean())
                return null;
            var elementType = type.GetElementType()!;
            var array = Array.CreateInstance(elementType, r.ReadInt32());
            for (int i = 0; i < array.Length; i++)
                array.SetValue(ReadObject(r, elementType), i);
            return array;
        }
        throw new NotSupportedException($"Worker type '{type}' is not supported");
    }

    static int ReadCollectionCount(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count < 0)
            throw new InvalidDataException("Worker collection length cannot be negative");
        return count;
    }
}
