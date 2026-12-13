pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories { google(); mavenCentral() }
}

// Keep AndroidX enabled even when CI invokes Gradle with a custom project-property set.
gradle.startParameter.setProjectProperties(
    gradle.startParameter.projectProperties + mapOf("android.useAndroidX" to "true")
)

rootProject.name = "ShareLink"
include(":android:ShareLink.Android")
