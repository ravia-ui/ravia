package dev.raviaui.rider

import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.fileEditor.OpenFileDescriptor
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.platform.lsp.api.LspServerManager
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import com.intellij.psi.PsiManager
import com.intellij.psi.impl.FakePsiElement
import org.eclipse.lsp4j.DefinitionParams
import org.eclipse.lsp4j.Position
import java.net.URI
import java.nio.file.Path

/**
 * Bridges every Go-to-Declaration invocation in Rider (including F12 / GotoDeclarationOnly /
 * RiderGotoDeclarationAction, Cmd+B, and Cmd+Click) to Ravia.LanguageServer's textDocument/definition.
 */
internal class RaviaGotoDeclarationHandler : GotoDeclarationHandler {
    override fun getGotoDeclarationTargets(
        sourceElement: PsiElement?,
        offset: Int,
        editor: Editor?
    ): Array<PsiElement>? {
        val project = sourceElement?.project ?: editor?.project ?: return null
        val vFile = sourceElement?.containingFile?.virtualFile
            ?: editor?.document?.let { FileDocumentManager.getInstance().getFile(it) }
            ?: return null
        if (!vFile.extension.equals("ravia", ignoreCase = true)) {
            return null
        }

        val doc = editor?.document ?: FileDocumentManager.getInstance().getDocument(vFile) ?: return null
        val targetOffset = when {
            offset in 0..doc.textLength -> offset
            editor != null -> editor.caretModel.offset.coerceIn(0, doc.textLength)
            else -> return null
        }

        val line = doc.getLineNumber(targetOffset)
        val character = targetOffset - doc.getLineStartOffset(line)

        val servers = LspServerManager.getInstance(project)
            .getServersForProvider(RaviaLspServerSupportProvider::class.java)
        if (servers.isEmpty()) {
            return null
        }

        val results = mutableListOf<PsiElement>()
        val seenKeys = HashSet<String>()

        for (server in servers) {
            val response = try {
                server.sendRequestSync(3000) { ls ->
                    ls.textDocumentService.definition(
                        DefinitionParams(server.getDocumentIdentifier(vFile), Position(line, character))
                    )
                }
            } catch (_: Throwable) {
                null
            } ?: continue

            val locations: List<Pair<String, Position>> = when {
                response.isLeft -> response.left.orEmpty().map { it.uri to it.range.start }
                response.isRight -> response.right.orEmpty().map { it.targetUri to it.targetSelectionRange.start }
                else -> emptyList()
            }

            for ((uriStr, pos) in locations) {
                val key = "$uriStr:${pos.line}:${pos.character}"
                if (!seenKeys.add(key)) continue
                val navElement = resolveTargetElement(project, uriStr, pos) ?: continue
                results.add(navElement)
            }
        }

        return if (results.isEmpty()) null else results.toTypedArray()
    }

    private fun resolveTargetElement(project: Project, uriStr: String, pos: Position): PsiElement? {
        val targetPath = try {
            Path.of(URI(uriStr))
        } catch (_: Throwable) {
            return null
        }

        val targetVf = LocalFileSystem.getInstance().findFileByNioFile(targetPath) ?: return null
        val targetPsiFile = PsiManager.getInstance(project).findFile(targetVf) ?: return null
        val targetDoc = FileDocumentManager.getInstance().getDocument(targetVf)
        val clampedLine = if (targetDoc != null && targetDoc.lineCount > 0) {
            pos.line.coerceIn(0, targetDoc.lineCount - 1)
        } else {
            pos.line.coerceAtLeast(0)
        }
        val targetOffset = if (targetDoc != null && targetDoc.lineCount > 0) {
            val lineStart = targetDoc.getLineStartOffset(clampedLine)
            val lineEnd = targetDoc.getLineEndOffset(clampedLine)
            (lineStart + pos.character.coerceAtLeast(0)).coerceIn(lineStart, lineEnd)
        } else {
            0
        }

        return RaviaLspTargetElement(targetPsiFile, targetVf, clampedLine, pos.character.coerceAtLeast(0), targetOffset)
    }

    private class RaviaLspTargetElement(
        private val targetFile: PsiFile,
        private val targetVirtualFile: VirtualFile,
        private val targetLine: Int,
        private val targetColumn: Int,
        private val offset: Int
    ) : FakePsiElement() {
        override fun getParent(): PsiElement = targetFile
        override fun getContainingFile(): PsiFile = targetFile
        override fun getTextOffset(): Int = offset
        override fun getName(): String = targetVirtualFile.name
        override fun canNavigate(): Boolean = true
        override fun canNavigateToSource(): Boolean = true

        override fun navigate(requestFocus: Boolean) {
            OpenFileDescriptor(targetFile.project, targetVirtualFile, targetLine, targetColumn)
                .navigate(requestFocus)
        }
    }
}
