using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace DarkSun.Host.Headless;

/// <summary>Fails a differential profile when an owned object changes outside its mapped output cells; private list storage is included.</summary>
internal static class DifferentialOwnedState
{
    public static string Snapshot(object root, params string[] omittedRootFields)
    {
        var result=new StringBuilder();var seen=new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Visit(object? value,int depth)
        {
            if(depth>32)throw new InvalidDataException("Owned-state graph exceeds bound");
            if(value is null){result.Append("null;");return;}
            var type=value.GetType();result.Append(type.FullName).Append(':');
            if(type.IsPrimitive || type.IsEnum || value is string || value is decimal)
            {result.Append(Convert.ToString(value,CultureInfo.InvariantCulture)).Append(';');return;}
            if(!type.IsValueType)
            {
                result.Append(RuntimeHelpers.GetHashCode(value)).Append(':');
                if(!seen.Add(value)){result.Append("seen;");return;}
            }
            if(value is Array array)
            {result.Append(array.Length).Append('[');foreach(var item in array)Visit(item,depth+1);result.Append(']');return;}
            var fields=new List<FieldInfo>();
            for(var owner=type;owner is not null;owner=owner.BaseType)
                fields.AddRange(owner.GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly));
            foreach(var field in fields.OrderBy(f=>f.DeclaringType!.FullName+"."+f.Name,StringComparer.Ordinal))
            {
                if(depth==0 && omittedRootFields.Contains(field.Name,StringComparer.Ordinal))continue;
                result.Append(field.Name).Append('=');Visit(field.GetValue(value),depth+1);
            }
        }
        Visit(root,0);return result.ToString();
    }
}
