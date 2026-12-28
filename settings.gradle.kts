pluginManagement {
    repositories {
        google {
            content {
                includeGroupByRegex("com\\.android.*")
                includeGroupByRegex("com\\.google.*")
                includeGroupByRegex("androidx.*")
            }
        }
        maven {
            name = "GoogleMavenCentralMirror"
            url = uri("https://maven-central.storage-download.googleapis.com/maven2/")
        }
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        maven {
            name = "GoogleMavenCentralMirror"
            url = uri("https://maven-central.storage-download.googleapis.com/maven2/")
        }
        mavenCentral()
        maven {
            name = "LocalOpenVpnMaven"
            url = uri(File(rootDir, "localmaven"))
        }
    }
}

rootProject.name = "OmniTunnel"

include(":core-model")
include(":core-security")
include(":core-engine")
include(":engine-proxy")
include(":engine-wireguard")
include(":engine-openvpn")
include(":engine-ssh")
include(":engine-sstp")
include(":engine-ikev2")
include(":engine-openconnect")
include(":app")
