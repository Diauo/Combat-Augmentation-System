using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Il2Cpp;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>
/// IL2CPP interop helpers:
///  · Native objects get fresh managed wrappers per call; always compare by Pointer, never ReferenceEquals.
///  · Always cast IL2CPP interfaces/base classes via TryCast&lt;T&gt;(), never C# `is`/`as`.
/// </summary>
internal static class Il2CppCompat
{
    internal static bool IsNull(IIl2CppObjectBase? obj) =>
        obj == null || obj.Pointer == IntPtr.Zero;

    internal static bool Same(IIl2CppObjectBase? a, IIl2CppObjectBase? b)
    {
        bool aNull = a == null || a.Pointer == IntPtr.Zero;
        bool bNull = b == null || b.Pointer == IntPtr.Zero;
        if (aNull || bNull)
            return aNull == bNull;
        return a!.Pointer == b!.Pointer;
    }

    internal static T? TryCast<T>(IIl2CppObjectBase? obj) where T : class =>
        obj == null || obj.Pointer == IntPtr.Zero ? null : obj.TryCast<T>();

    internal static IReadOnlyList<T> Enumerate<T>(Il2CppSystem.Collections.Generic.IEnumerable<T>? source) =>
        source == null ? Array.Empty<T>() : Il2CppConversions.ToManagedList(source);
}
