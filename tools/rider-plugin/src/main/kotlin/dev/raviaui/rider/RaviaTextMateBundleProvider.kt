package dev.raviaui.rider

import com.intellij.ide.plugins.PluginManagerCore
import com.intellij.openapi.extensions.PluginId
import org.jetbrains.plugins.textmate.api.TextMateBundleProvider
import java.nio.file.Files
import java.nio.file.Path

internal class RaviaTextMateBundleProvider : TextMateBundleProvider {
    override fun getBundles(): List<TextMateBundleProvider.PluginBundle> {
        val pluginPath = PluginManagerCore.getPlugin(PluginId.getId("dev.raviaui.rider"))?.pluginPath
            ?: return emptyList()

        val directDir = pluginPath.resolve("textmate")
        if (Files.isDirectory(directDir)) {
            return listOf(TextMateBundleProvider.PluginBundle("Ravia", directDir))
        }

        val extracted = extractBundledTextMateDir() ?: return emptyList()
        return listOf(TextMateBundleProvider.PluginBundle("Ravia", extracted))
    }

    private fun extractBundledTextMateDir(): Path? {
        val loader = javaClass.classLoader
        val tempDir = Files.createTempDirectory("ravia-textmate-")
        val syntaxesDir = Files.createDirectories(tempDir.resolve("syntaxes"))
        val files = mapOf(
            "textmate/package.json" to tempDir.resolve("package.json"),
            "textmate/language-configuration.json" to tempDir.resolve("language-configuration.json"),
            "textmate/syntaxes/ravia.tmLanguage.json" to syntaxesDir.resolve("ravia.tmLanguage.json")
        )
        for ((resourcePath, targetPath) in files) {
            val stream = loader.getResourceAsStream(resourcePath) ?: return null
            stream.use { Files.copy(it, targetPath) }
        }
        return tempDir
    }
}
