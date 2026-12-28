# Keep native JNI & serialization classes
-keep class hev.htproxy.** { *; }
-keep class org.infradead.libopenconnect.** { *; }
-keep class de.blinkt.openvpn.** { *; }
-keep class com.wireguard.** { *; }
-keep class com.jcraft.jsch.** { *; }
-keepattributes *Annotation*, Signature, InnerClasses, EnclosingMethod
