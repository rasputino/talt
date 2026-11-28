using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Talt.Core.Determinism;

/// <summary>
/// Tells whether an unmanaged type can be copied as raw bytes into a save or a fingerprint: it must have no
/// padding bytes, because padding holds whatever was in memory and differs between runs and platforms
/// (feature 014 had to fix <c>Site</c> on ARM64 for this reason).
/// </summary>
/// <typeparam name="T">The unmanaged type.</typeparam>
public static class RawLayout<T>
    where T : unmanaged
{
    /// <summary>True when every byte of <typeparamref name="T"/> belongs to a field.</summary>
    public static readonly bool HasNoPadding = RawLayout.IsDense(typeof(T));
}

/// <summary>Layout inspection behind <see cref="RawLayout{T}"/>.</summary>
public static class RawLayout
{
    private static readonly MethodInfo SizeOfMethod = typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!;

    /// <summary>Throws when <typeparamref name="T"/> has padding bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnsureNoPadding<T>()
        where T : unmanaged
    {
        if (!RawLayout<T>.HasNoPadding)
        {
            ThrowPadded(typeof(T));
        }
    }

    /// <summary>Size of <paramref name="type"/> as the runtime lays it out.</summary>
    public static int SizeOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.IsPointer ? IntPtr.Size : (int)SizeOfMethod.MakeGenericMethod(type).Invoke(null, null)!;
    }

    /// <summary>True when the bytes of all fields (recursively) add up to the type's size.</summary>
    public static bool IsDense(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.IsPrimitive || type.IsEnum || type.IsPointer)
        {
            return true;
        }

        return IsDense(type, []);
    }

    internal static void ThrowPadded(Type type) =>
        throw new InvalidOperationException(
            $"{type.FullName} has padding bytes ({FieldBytes(type, [])} bytes of fields in {SizeOf(type)}), so its raw bytes " +
            "differ between runs and platforms. Reorder or widen its fields, or write the fields one by one.");

    private static bool IsDense(Type type, HashSet<Type> path)
    {
        // Overlapping fields (explicit layout) are never safe to copy as raw state.
        if (type.StructLayoutAttribute is { Value: LayoutKind.Explicit })
        {
            return false;
        }

        return FieldBytes(type, path) == SizeOf(type);
    }

    /// <summary>Bytes of every field, recursively; padding between fields is not counted.</summary>
    private static int FieldBytes(Type type, HashSet<Type> path)
    {
        if (type.IsPrimitive || type.IsEnum || type.IsPointer)
        {
            return SizeOf(type);
        }

        if (type.StructLayoutAttribute is { Value: LayoutKind.Explicit })
        {
            return 0;
        }

        if (!path.Add(type))
        {
            return 0;
        }

        try
        {
            var inline = type.GetCustomAttribute<InlineArrayAttribute>();
            var total = 0;
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var fixedBuffer = field.GetCustomAttribute<FixedBufferAttribute>();
                total += fixedBuffer is not null
                    ? FieldBytes(fixedBuffer.ElementType, path) * fixedBuffer.Length
                    : FieldBytes(field.FieldType, path);
            }

            return inline is null ? total : total * inline.Length;
        }
        finally
        {
            path.Remove(type);
        }
    }
}
