package dev.raviaui.rider

import com.intellij.execution.configurations.GeneralCommandLine
import com.intellij.ide.plugins.PluginManagerCore
import com.intellij.openapi.editor.DefaultLanguageHighlighterColors
import com.intellij.openapi.editor.colors.TextAttributesKey
import com.intellij.openapi.extensions.PluginId
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.platform.lsp.api.LspServerSupportProvider
import com.intellij.platform.lsp.api.ProjectWideLspServerDescriptor
import com.intellij.platform.lsp.api.customization.LspCustomization
import com.intellij.platform.lsp.api.customization.LspSemanticTokensSupport
import java.io.File
import java.nio.file.Files
import java.nio.file.Path

internal class RaviaLspServerSupportProvider : LspServerSupportProvider {
    override fun fileOpened(
        project: Project,
        file: VirtualFile,
        serverStarter: LspServerSupportProvider.LspServerStarter
    ) {
        if (file.extension.equals("ravia", ignoreCase = true)) {
            serverStarter.ensureServerStarted(RaviaLspServerDescriptor(project))
        }
    }
}

internal class RaviaLspServerDescriptor(project: Project) :
    ProjectWideLspServerDescriptor(project, "Ravia UI") {

    override fun isSupportedFile(file: VirtualFile): Boolean =
        file.extension.equals("ravia", ignoreCase = true)

    override val lspCustomization: LspCustomization = object : LspCustomization() {
        override val semanticTokensCustomizer = object : LspSemanticTokensSupport() {
            override val tokenTypes: List<String> = super.tokenTypes + "field"

            override fun getTextAttributesKey(tokenType: String, modifiers: List<String>): TextAttributesKey? =
                when (tokenType) {
                    "struct", "type" -> DefaultLanguageHighlighterColors.CLASS_NAME
                    "field" -> DefaultLanguageHighlighterColors.INSTANCE_FIELD
                    else -> super.getTextAttributesKey(tokenType, modifiers)
                }
        }
    }

    override fun createCommandLine(): GeneralCommandLine {
        val lspDll = resolveLspDllPath(project)
            ?: error("Could not locate Ravia.LanguageServer.dll. Set RAVIA_LSP_PATH or run 'make build-lsp'.")
        val dotnetExe = resolveDotnetExecutable()
        val cmd = GeneralCommandLine(dotnetExe, "exec", lspDll.toString())
            .withWorkDirectory(project.basePath)
            .withCharset(Charsets.UTF_8)
        val dotnetDir = Path.of(dotnetExe).parent?.toString()
        if (dotnetDir != null && System.getenv("DOTNET_ROOT").isNullOrBlank()) {
            cmd.withEnvironment("DOTNET_ROOT", dotnetDir)
        }
        return cmd
    }

    companion object {
        private const val PLUGIN_ID = "dev.raviaui.rider"
        private const val LSP_DLL_NAME = "Ravia.LanguageServer.dll"

        internal fun resolveLspDllPath(project: Project): Path? {
            // 1. Explicit environment variable override.
            val envPath = System.getenv("RAVIA_LSP_PATH")
            if (!envPath.isNullOrBlank()) {
                val p = Path.of(envPath)
                if (Files.isRegularFile(p)) return p
            }

            // 2. Local repository dev build override (Debug preferred for live iteration, then Release).
            val basePath = project.basePath
            if (!basePath.isNullOrBlank()) {
                val candidates = listOf(
                    Path.of(basePath, "src", "Ravia.LanguageServer", "bin", "Debug", "net11.0", LSP_DLL_NAME),
                    Path.of(basePath, "src", "Ravia.LanguageServer", "bin", "Release", "net11.0", LSP_DLL_NAME),
                    Path.of(basePath, "src", "Ravia.LanguageServer", "bin", "Release", "net11.0", "publish", LSP_DLL_NAME)
                )
                candidates.firstOrNull { Files.isRegularFile(it) }?.let { return it }
            }

            // 3. Bundled LSP inside the installed Rider plugin directory.
            val pluginDir = PluginManagerCore.getPlugin(PluginId.getId(PLUGIN_ID))?.pluginPath
            if (pluginDir != null) {
                val bundled = pluginDir.resolve("lsp").resolve(LSP_DLL_NAME)
                if (Files.isRegularFile(bundled)) return bundled
            }

            return null
        }

        internal fun resolveDotnetExecutable(): String {
            val envDotnet = System.getenv("DOTNET_ROOT")?.let { Path.of(it, "dotnet") }
            if (envDotnet != null && Files.isExecutable(envDotnet)) {
                return envDotnet.toString()
            }

            val macCandidates = listOf(
                "/usr/local/share/dotnet/dotnet",
                "/opt/homebrew/bin/dotnet",
                "/usr/bin/dotnet"
            )
            macCandidates.firstOrNull { File(it).canExecute() }?.let { return it }
            return "dotnet"
        }
    }
}
