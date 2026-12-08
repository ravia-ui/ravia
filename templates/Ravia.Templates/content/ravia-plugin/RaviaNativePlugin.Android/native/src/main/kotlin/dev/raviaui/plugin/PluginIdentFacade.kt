package dev.raviaui.plugin

/**
 * Thin `@JvmStatic` Kotlin facade callable via `JNIEnv` from C# without `AppCompatActivity`
 * or `Microsoft.Maui.Controls`.
 */
object PluginIdentFacade {
    @JvmStatic
    fun ping(seed: Int): Int = seed + 1
}
