// Enforce AndroidX as a Gradle project property for CI and local builds.
gradle.startParameter.setProjectProperties(
    gradle.startParameter.projectProperties + mapOf("android.useAndroidX" to "true")
)

pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }
dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories { google(); mavenCentral() }
}
rootProject.name = "ShareLink"
include(":android:ShareLink.Android")
