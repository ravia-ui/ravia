package dev.raviaui.rider

import com.intellij.ide.FileIconProvider
import com.intellij.ide.IconProvider
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.IconLoader
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import javax.swing.Icon

internal object RaviaIcons {
    val RaviaFile: Icon = IconLoader.getIcon("/icons/raviaFile.svg", RaviaIcons::class.java)
}

internal class RaviaFileIconProvider : FileIconProvider, DumbAware {
    override fun getIcon(file: VirtualFile, flags: Int, project: Project?): Icon? {
        if (!file.isDirectory && file.extension.equals("ravia", ignoreCase = true)) {
            return RaviaIcons.RaviaFile
        }
        return null
    }
}

internal class RaviaIconProvider : IconProvider(), DumbAware {
    override fun getIcon(element: PsiElement, flags: Int): Icon? {
        val file = (element as? PsiFile)?.virtualFile ?: return null
        if (!file.isDirectory && file.extension.equals("ravia", ignoreCase = true)) {
            return RaviaIcons.RaviaFile
        }
        return null
    }
}
