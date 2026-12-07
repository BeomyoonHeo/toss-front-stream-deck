import java.util.Properties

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
        // 버전은 kiosk/VERSION 한 곳에 적는다. 앞자리는 통신 규격 번호와 같다(시험이 확인한다).
        // versionCode 는 버전에서 계산한다(4.1.2 → 40102). 낮아지면 Android 가 덮어 설치를 막는다.
        val version = rootProject.file("VERSION").readText().trim()
        val (major, minor, patch) = version.split(".").map(String::toInt)
        versionCode = major * 10000 + minor * 100 + patch
        versionName = version
    }

    // 배포용 서명 키는 kiosk/signing/ 에 두고 git 에 넣지 않는다. 없으면 release 빌드는 서명하지 않고,
    // debug 빌드는 PC 마다 있는 debug 키로 서명한다.
    val releaseKey = rootProject.file("signing/release.properties").takeIf { it.exists() }?.let { file ->
        Properties().apply { file.inputStream().use { load(it) } }
    }
    signingConfigs {
        if (releaseKey != null) create("release") {
            storeFile = rootProject.file("signing/" + releaseKey.getProperty("storeFile"))
            storePassword = releaseKey.getProperty("storePassword")
            keyAlias = releaseKey.getProperty("keyAlias")
            keyPassword = releaseKey.getProperty("keyPassword")
        }
    }
    buildTypes {
        getByName("release") {
            signingConfig = signingConfigs.findByName("release")
        }
        // 키가 있으면 debug 도 같은 키로 서명한다. 덱에 깔린 release 앱 위에 개발 빌드를 데이터째 덮어 깔 수 있다.
        // 덮어 깔아도 adb 로 기기 소유자를 풀 수는 없다. Android 는 지정할 때 깔려 있던 앱이 testOnly 였는지만 본다.
        getByName("debug") {
            signingConfigs.findByName("release")?.let { signingConfig = it }
        }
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
