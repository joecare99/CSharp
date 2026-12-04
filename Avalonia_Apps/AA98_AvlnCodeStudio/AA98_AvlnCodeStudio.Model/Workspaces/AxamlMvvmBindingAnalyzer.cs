using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace AA98_AvlnCodeStudio.Model.Workspaces;

public sealed class AxamlMvvmBindingAnalyzer
{
    private static readonly XNamespace s_avaloniaNamespace = "https://github.com/avaloniaui";
    private static readonly XNamespace s_xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const int MaximumMarkupLength = 1_000_000;

    public IReadOnlyList<AxamlMvvmMemberRequirement> Analyze(string markup)
    {
        ArgumentNullException.ThrowIfNull(markup);
        if (markup.Length > MaximumMarkupLength)
        {
            throw new InvalidDataException("AXAML markup exceeds the MVVM binding analysis size limit.");
        }

        XDocument document = ParseMarkup(markup);
        XElement root = document.Root
            ?? throw new InvalidDataException("AXAML must have a root control.");
        List<AxamlMvvmMemberRequirement> requirements = [];
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (element != root && HasBindingScopeBoundaryAncestor(element, root))
            {
                continue;
            }

            if (element != root && IsBindingScopeBoundary(element))
            {
                if (AxamlBindingMarkup.ContainsBindingExpression(element))
                {
                    throw new InvalidDataException(
                        $"Bindings inside '{element.Name.LocalName}' or its nested DataContext/x:DataType use a different or unresolved source or static type and cannot be planned safely.");
                }

                continue;
            }

            if (AxamlBindingMarkup.IsBindingObject(element))
            {
                throw new InvalidDataException(
                    $"The Avalonia {element.Name.LocalName} object element cannot be planned safely; use a supported binding expression instead.");
            }

            if (element.Name.Namespace != s_avaloniaNamespace)
            {
                continue;
            }

            string controlName = element.Name.LocalName;
            if (!AxamlControlCatalog.TryGet(controlName, out AxamlControlCapability capability))
            {
                continue;
            }

            foreach (AxamlBindablePropertyCapability bindableProperty in capability.BindableProperties)
            {
                XAttribute? attribute = element.Attribute(bindableProperty.Name);
                Func<string, string?> namespaceResolver = AxamlBindingMarkup.CreateNamespaceResolver(element);
                if (attribute is null
                    || !TryReadBindingPath(attribute.Value, namespaceResolver, out string bindingPath))
                {
                    continue;
                }

                if (AxamlBindingMarkup.HasExplicitSource(attribute.Value, namespaceResolver))
                {
                    throw new InvalidDataException(
                        $"Binding on {controlName}.{bindableProperty.Name} has an explicit source and cannot be planned as a ViewModel member.");
                }

                if (bindingPath.Contains('.')
                    || bindingPath.Contains('[')
                    || bindingPath.Contains(']')
                    || bindingPath.Contains('(')
                    || bindingPath.Contains(')')
                    || bindingPath.Contains('/')
                    || bindingPath.Contains('?'))
                {
                    throw new InvalidDataException(
                        $"Binding '{bindingPath}' on {controlName}.{bindableProperty.Name} is not a simple ViewModel member and cannot be planned safely.");
                }

                requirements.Add(new AxamlMvvmMemberRequirement(
                    bindingPath,
                    bindableProperty.TypeName,
                    bindableProperty.IsCommand));
            }
        }

        return requirements;
    }

    private static bool HasBindingScopeBoundaryAncestor(XElement element, XElement root)
    {
        return element.Ancestors()
            .TakeWhile(ancestor => ancestor != root)
            .Any(IsBindingScopeBoundary);
    }

    private static bool IsBindingScopeBoundary(XElement element)
    {
        if (element.Name.LocalName is "DataTemplate"
            or "TreeDataTemplate"
            or "HierarchicalDataTemplate"
            or "ItemsPanelTemplate"
            or "ControlTemplate")
        {
            return true;
        }

        return element.Attribute(s_xamlNamespace + "DataType") is not null
            || element.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)
            || element.Elements().Any(static child =>
                child.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal))
            || element.Attributes().Any(static attribute =>
                attribute.Name.LocalName == "DataContext"
                || attribute.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal));
    }

    private static XDocument ParseMarkup(string markup)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumMarkupLength,
        };
        using StringReader input = new(markup);
        using XmlReader reader = XmlReader.Create(input, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static bool TryReadBindingPath(
        string value,
        Func<string, string?> namespaceResolver,
        out string path)
    {
        path = string.Empty;
        if (AxamlEditableBinding.ReadPath(value, out _, out _, namespaceResolver) is { } editablePath)
        {
            path = editablePath;
            return true;
        }

        ReadOnlySpan<char> expression = value.AsSpan().Trim();
        if (expression.Length < 2 || expression[0] != '{')
        {
            return false;
        }

        ReadOnlySpan<char> body = expression[1..].TrimStart();
        int keywordLength = AxamlBindingMarkup.GetBindingKeywordLength(body, namespaceResolver);
        if (keywordLength == 0)
        {
            return false;
        }
        if (expression[^1] != '}')
        {
            throw new InvalidDataException("The binding expression is missing its closing brace.");
        }

        expression = body[keywordLength..^1].Trim();
        if (expression.Length == 0)
        {
            throw new InvalidDataException("A binding used by MVVM planning must specify a member path.");
        }

        int comma = expression.IndexOf(',');
        ReadOnlySpan<char> pathToken = (comma < 0 ? expression : expression[..comma]).Trim();
        if (pathToken.StartsWith("Path=", StringComparison.Ordinal))
        {
            pathToken = pathToken["Path=".Length..].Trim();
        }

        path = pathToken.ToString();
        if (!AxamlMvvmMemberName.IsValid(path))
        {
            throw new InvalidDataException("The binding path is malformed or not a simple member name.");
        }

        return true;
    }

}

internal static class AxamlBindingMarkup
{
    private const string AvaloniaNamespace = "https://github.com/avaloniaui";

    public static bool ContainsBindingExpression(XElement element)
    {
        foreach (XElement descendant in element.DescendantsAndSelf())
        {
            Func<string, string?> namespaceResolver = CreateNamespaceResolver(descendant);
            if (IsBindingObject(descendant)
                || descendant.Attributes().Any(attribute =>
                    !attribute.IsNamespaceDeclaration
                    && IsBindingExpression(attribute.Value, namespaceResolver))
                || descendant.Nodes().OfType<XText>()
                    .Any(text => IsBindingExpression(text.Value, namespaceResolver)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsBindingObject(XElement element)
    {
        return element.Name.NamespaceName == AvaloniaNamespace
            && element.Name.LocalName is "Binding" or "CompiledBinding" or "ReflectionBinding";
    }

    public static Func<string, string?> CreateNamespaceResolver(XElement element)
    {
        return prefix => prefix.Length == 0
            ? element.GetDefaultNamespace().NamespaceName
            : element.GetNamespaceOfPrefix(prefix)?.NamespaceName;
    }

    public static bool IsBindingExpression(string value, Func<string, string?>? namespaceResolver = null)
    {
        ReadOnlySpan<char> expression = value.AsSpan().Trim();
        if (expression.Length < 2 || expression[0] != '{')
        {
            return false;
        }

        ReadOnlySpan<char> body = expression[1..].TrimStart();
        return GetBindingKeywordLength(body, namespaceResolver) != 0;
    }

    public static int GetBindingKeywordLength(
        ReadOnlySpan<char> body,
        Func<string, string?>? namespaceResolver = null)
    {
        int tokenEnd = 0;
        while (tokenEnd < body.Length
            && !char.IsWhiteSpace(body[tokenEnd])
            && body[tokenEnd] is not ',' and not '}')
        {
            tokenEnd++;
        }

        ReadOnlySpan<char> token = body[..tokenEnd];
        int separator = token.IndexOf(':');
        int prefixLength = 0;
        ReadOnlySpan<char> keywordBody = body;
        if (separator >= 0)
        {
            if (separator == 0
                || token[(separator + 1)..].IndexOf(':') >= 0
                || namespaceResolver is null
                || !string.Equals(
                    namespaceResolver(token[..separator].ToString()),
                    AvaloniaNamespace,
                    StringComparison.Ordinal))
            {
                return 0;
            }

            prefixLength = separator + 1;
            keywordBody = body[prefixLength..];
        }
        else if (namespaceResolver is not null
            && namespaceResolver(string.Empty) is { Length: > 0 } defaultNamespace
            && !string.Equals(defaultNamespace, AvaloniaNamespace, StringComparison.Ordinal))
        {
            return 0;
        }

        foreach (string keyword in new[] { "Binding", "CompiledBinding", "ReflectionBinding" })
        {
            if (keywordBody.StartsWith(keyword, StringComparison.Ordinal)
                && (keywordBody.Length == keyword.Length
                    || char.IsWhiteSpace(keywordBody[keyword.Length])
                    || keywordBody[keyword.Length] is ',' or '}'))
            {
                return prefixLength + keyword.Length;
            }
        }

        return 0;
    }

    public static bool HasExplicitSource(string value, Func<string, string?>? namespaceResolver = null)
    {
        if (!IsBindingExpression(value, namespaceResolver))
        {
            return false;
        }

        string expression = value.Trim();
        int end = expression.EndsWith('}') ? expression.Length - 1 : expression.Length;
        string body = expression[1..end].Trim();
        body = body[GetBindingKeywordLength(body.AsSpan(), namespaceResolver)..].Trim();
        string[] options = body.Split(',');
        return options.Skip(1).Any(static option =>
        {
            int equals = option.IndexOf('=');
            if (equals < 0)
            {
                return false;
            }

            string name = option[..equals].Trim();
            return string.Equals(name, "Source", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "ElementName", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "RelativeSource", StringComparison.OrdinalIgnoreCase);
        });
    }
}
