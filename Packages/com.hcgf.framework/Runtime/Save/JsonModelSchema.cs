using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace HCGF.Save
{
    /// <summary>Rejects known lossy DTO shapes for the default codec. Custom serializers own their schema rules.</summary>
    internal static class JsonModelSchema
    {
        private static readonly HashSet<Type> Validated = new HashSet<Type>();
        internal static void Validate(Type type)
        {
            if (Validated.Contains(type)) return;
            Inspect(type, new HashSet<Type>(), type.Name, false);
            Validated.Add(type);
        }
        private static void Inspect(Type type, HashSet<Type> visiting, string path, bool collectionElement)
        {
            if (type == typeof(string) || type.IsEnum || type.IsPrimitive) return;
            if (type.IsArray)
            {
                if (collectionElement || type.GetArrayRank() != 1) Reject(path, "nested or multidimensional arrays");
                Inspect(type.GetElementType(), visiting, path + "[]", true); return;
            }
            if (type.IsGenericType)
            {
                if (collectionElement || type.GetGenericTypeDefinition() != typeof(List<>)) Reject(path, "unsupported generic collection/value");
                Inspect(type.GetGenericArguments()[0], visiting, path + "[]", true); return;
            }
            if (type == typeof(decimal) || type == typeof(DateTime) || type.IsInterface || type.IsAbstract ||
                typeof(UnityEngine.Object).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type) || !type.IsSerializable)
                Reject(path, "unsupported value/reference");
            if (!visiting.Add(type)) Reject(path, "recursive inline data");
            var count = 0;
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
                foreach (var field in current.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (field.IsNotSerialized) continue;
                    if (!field.IsPublic && !Attribute.IsDefined(field, typeof(SerializeField)) && !Attribute.IsDefined(field, typeof(SerializeReference))) continue;
                    if (field.IsInitOnly || Attribute.IsDefined(field, typeof(SerializeReference))) Reject(path + "." + field.Name, "readonly or polymorphic field");
                    count++;
                    Inspect(field.FieldType, visiting, path + "." + field.Name, false);
                }
            visiting.Remove(type);
            if (count == 0) Reject(path, "no serialized fields (properties are not saved)");
        }
        private static void Reject(string path, string reason)
            => throw new NotSupportedException("JsonUtility save schema '" + path + "': " + reason + ". Use supported DTO fields or explicitly install a compatible custom ISerializer.");
    }
}
