plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

android {
    namespace = "org.omnitunnel.vpn"
    compileSdk = 35

    defaultConfig {
        applicationId = "org.omnitunnel.vpn"
        minSdk = 24
        targetSdk = 35
        versionCode = 11
        versionName = "2.2.6"

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    splits {
        abi {
            isEnable = true
            reset()
            include("arm64-v8a", "armeabi-v7a", "x86_64", "x86")
            isUniversalApk = true
        }
    }

    signingConfigs {
        create("release") {
            val ks = rootProject.file("keystore/omnitunnel-release.jks")
            if (ks.exists()) {
                storeFile = ks
                storePassword = System.getenv("OMNI_STORE_PASSWORD") ?: "OmniTunnelLocalRelease2026!"
                keyAlias = System.getenv("OMNI_KEY_ALIAS") ?: "omnitunnel"
                keyPassword = System.getenv("OMNI_KEY_PASSWORD") ?: "OmniTunnelLocalRelease2026!"
                enableV1Signing = true
                enableV2Signing = true
                enableV3Signing = true
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            isShrinkResources = false
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
            signingConfig = signingConfigs.getByName("release")
        }
        debug {
            applicationIdSuffix = ".debug"
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }

    packaging {
        jniLibs {
            useLegacyPackaging = true
            pickFirsts += listOf("**/libc++_shared.so")
        }
        resources {
            excludes += setOf("/META-INF/{AL2.0,LGPL2.1}", "META-INF/DEPENDENCIES")
        }
    }
}

dependencies {
    implementation(project(":core-model"))
    implementation(project(":core-security"))
    implementation(project(":core-engine"))
    implementation(project(":engine-proxy"))
    implementation(project(":engine-wireguard"))
    implementation(project(":engine-openvpn"))
    implementation(project(":engine-ssh"))
    implementation(project(":engine-sstp"))
    implementation(project(":engine-ikev2"))
    implementation(project(":engine-openconnect"))

    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.appcompat)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.navigation.compose)

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.material.icons.extended)
    debugImplementation(libs.androidx.compose.ui.tooling)

    implementation(libs.androidx.camera.core)
    implementation(libs.androidx.camera.camera2)
    implementation(libs.androidx.camera.lifecycle)
    implementation(libs.androidx.camera.view)
    implementation(libs.zxing.core)

    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.kotlinx.serialization.json)

    testImplementation(libs.junit)
}

// Installer compatibility: omit optional compiled ART startup profiles from this release.
tasks.matching { it.name == "compileReleaseArtProfile" }.configureEach { enabled = false }
