using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
namespace RoslynSentinel.Engines.Advanced;

public class DocumentationEngine
{
    private readonly IWorkspaceReader _workspaceManager;

    public DocumentationEngine(IWorkspaceReader workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<DocumentEditResult> GenerateXmlDocumentationStubsAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                     && !m.GetLeadingTrivia().Any(t =>
                            t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                            t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)));

        // The stub is built with explicit trivia at the method's own indentation instead of re-spacing the whole file;
        // FormatAnnotatedTextAsync then gives the inserted lines the resolved line ending.
        var text = await document.GetTextAsync(cancellationToken);
        var newRoot = root.ReplaceNodes(methods, (oldMethod, newMethod) =>
        {
            var line = text.Lines.GetLineFromPosition(oldMethod.SpanStart);
            var linePrefix = text.ToString(TextSpan.FromBounds(line.Start, oldMethod.SpanStart));
            var startsLine = string.IsNullOrWhiteSpace(linePrefix);
            var indentText = linePrefix[..(linePrefix.Length - linePrefix.TrimStart().Length)];

            var sb = new System.Text.StringBuilder();
            void AppendDocLine(string content) => sb.Append(indentText).Append("/// ").Append(content).Append('\n');
            AppendDocLine("<summary>");
            AppendDocLine($"TODO: Add description for {newMethod.Identifier.Text}.");
            AppendDocLine("</summary>");

            foreach (var param in newMethod.ParameterList.Parameters)
            {
                AppendDocLine($"<param name=\"{param.Identifier.Text}\">TODO: Describe {param.Identifier.Text}.</param>");
            }

            if (newMethod.ReturnType.ToString() != "void" && newMethod.ReturnType.ToString() != "Task")
            {
                AppendDocLine("<returns>TODO: Describe return value.</returns>");
            }

            // The declaration's indentation moves after the stub, so stub lines and declaration share it; a method that
            // does not start its line gets the stub on a new line.
            var leading = newMethod.GetLeadingTrivia();
            if (leading.Count > 0 && leading[leading.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                leading = leading.RemoveAt(leading.Count - 1);
            }

            if (!startsLine)
            {
                leading = leading.Add(SyntaxFactory.EndOfLine("\n"));
            }

            leading = leading.AddRange(SyntaxFactory.ParseLeadingTrivia(sb.ToString()));
            if (indentText.Length > 0)
            {
                leading = leading.Add(SyntaxFactory.Whitespace(indentText));
            }

            return newMethod.WithLeadingTrivia(leading);
        });

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> DocumentPocoFieldsAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className);
        if (classNode == null)
        {
            throw DeclarationNotFound.NotFound("Class '" + className + "' not found in '" + filePath + "'.", "class", nameof(className), className, root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classDecl => classDecl.Identifier.Text), filePath.ToString(), MissingTargetKinds.Class, className);
        }

        var originalText = (await document.GetTextAsync(cancellationToken)).ToString();
        var addedUsing = false;
        var addedAttribute = false;
        if (!root.Usings.Any(u => u.Name?.ToString() == "System.ComponentModel"))
        {
            root = AnnotatedInsertionHelper.AddUsingDirective(root, "System.ComponentModel");
            addedUsing = true;
            classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className);
        }

        // Properties, plus public instance fields. A multi-variable field (public int a, b;) is skipped:
        // one attribute would describe two names.
        var members = classNode!.Members.Where(m => m switch
        {
            PropertyDeclarationSyntax => true,
            FieldDeclarationSyntax field => field.Declaration.Variables.Count == 1
                && field.Modifiers.Any(SyntaxKind.PublicKeyword)
                && !field.Modifiers.Any(SyntaxKind.ConstKeyword)
                && !field.Modifiers.Any(SyntaxKind.StaticKeyword),
            _ => false
        }).ToList();
        var newClassNode = classNode.ReplaceNodes(members, (oldMember, newMember) =>
        {
            var name = newMember switch
            {
                PropertyDeclarationSyntax prop => prop.Identifier.Text,
                FieldDeclarationSyntax fieldDecl => fieldDecl.Declaration.Variables[0].Identifier.Text,
                _ => string.Empty
            };
            var isReadOnlyField = newMember is FieldDeclarationSyntax readOnlyCandidate && readOnlyCandidate.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);
            var description = isReadOnlyField ? $"Gets the {name}." : $"Gets or sets the {name}.";
            var attr = SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.Attribute(SyntaxFactory.ParseName("Description"))
                    .WithArgumentList(SyntaxFactory.AttributeArgumentList(SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.AttributeArgument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(description))))))));
            if (newMember.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() is "Description" or "DescriptionAttribute" or "System.ComponentModel.Description" or "System.ComponentModel.DescriptionAttribute"))
            {
                return newMember;
            }

            addedAttribute = true;
            // AppendAttributeLists is typed to PropertyDeclarationSyntax, so fields use AddAttributeLists directly.
            return newMember switch
            {
                PropertyDeclarationSyntax prop => AnnotatedInsertionHelper.AppendAttributeLists(prop, [attr]),
                FieldDeclarationSyntax field => field.AddAttributeLists(attr.WithAdditionalAnnotations(Microsoft.CodeAnalysis.Formatting.Formatter.Annotation)),
                _ => newMember
            };
        });

        if (!addedUsing && !addedAttribute)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = originalText,
                Message = "Every property and public field already has a [Description] - nothing to add."
            };
        }

        var newRoot = root.ReplaceNode(classNode, newClassNode);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }
}
