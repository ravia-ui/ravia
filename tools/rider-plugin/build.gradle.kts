import org.jetbrains.intellij.platform.gradle.TestFrameworkType
import org.jetbrains.kotlin.gradle.dsl.JvmTarget
import org.jetbrains.kotlin.gradle.tasks.KotlinCompile

plugins {
    id("java")
    id("org.jetbrains.kotlin.jvm") version "2.4.21"
    id("org.jetbrains.intellij.platform") version "2.20.1"
}

group = providers.gradleProperty("pluginGroup").get()
version = providers.gradleProperty("pluginVersion").get()

repositories {
    mavenCentral()
    intellijPlatform {
        defaultRepositories()
    }
}

val localRiderPath = providers.gradleProperty("riderLocalPath").orNull
    ?: listOf(
        "/Applications/Rider.app/Contents",
        "/Applications/Rider.app"
    ).firstOrNull { file(it).exists() }

dependencies {
    intellijPlatform {
        if (localRiderPath != null) {
            local(localRiderPath)
        } else {
            rider(providers.gradleProperty("riderVersion").get())
        }
        bundledPlugin("org.jetbrains.plugins.textmate")
        testFramework(TestFrameworkType.Platform)
    }
    testImplementation("junit:junit:4.13.2")
}

java {
    sourceCompatibility = JavaVersion.VERSION_21
    targetCompatibility = JavaVersion.VERSION_21
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_21)
    }
}

val syncTextMateGrammar by tasks.registering(Copy::class) {
    from(rootProject.file("../grammar/ravia.tmLanguage.json"))
    into(layout.buildDirectory.dir("generated-resources/textmate/syntaxes"))
}

sourceSets {
    main {
        resources {
            srcDir(syncTextMateGrammar.map { it.destinationDir.parentFile.parentFile })
        }
    }
}

val lspPublishDir = rootProject.file("../../src/Ravia.LanguageServer/bin/Release/net11.0/publish")

tasks {
    withType<KotlinCompile>().configureEach {
        compilerOptions {
            jvmTarget.set(JvmTarget.JVM_21)
        }
    }

    processResources {
        dependsOn(syncTextMateGrammar)
    }

    prepareSandbox {
        from(file("src/main/resources/textmate")) {
            into("${intellijPlatform.projectName.get()}/textmate")
        }
        from(rootProject.file("../grammar/ravia.tmLanguage.json")) {
            into("${intellijPlatform.projectName.get()}/textmate/syntaxes")
        }
        if (lspPublishDir.exists()) {
            from(lspPublishDir) {
                into("${intellijPlatform.projectName.get()}/lsp")
            }
        }
    }

    patchPluginXml {
        sinceBuild.set(providers.gradleProperty("sinceBuild"))
    }

    buildSearchableOptions {
        enabled = false
    }
}
