plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

android {
    namespace = "dev.tfdeck.kiosk"
    compileSdk = 36

    defaultConfig {
        applicationId = "dev.tfdeck.kiosk"
        // LineageOS 18.1 = Android 11
        minSdk = 30
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
    }

    buildFeatures {
        compose = true
    }

    // app 과 두 handler 가 같은 예제 메시지로 테스트한다
    sourceSets {
        getByName("test") {
            resources.srcDir("../../protocol/fixtures")
        }
    }
}

dependencies {
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.foundation)
    implementation(libs.androidx.activity.compose)
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.kotlinx.coroutines.android)

    testImplementation(libs.junit)
}
