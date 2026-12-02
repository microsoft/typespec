package encode.numeric.implementation;

import io.clientcore.core.serialization.json.JsonReader;
import io.clientcore.core.serialization.json.JsonToken;
import java.io.IOException;

/**
 * Shared implementation utilities.
 */
public final class ClientUtils {
    private ClientUtils() {
    }

    public static String readEncodedInteger(JsonReader reader) throws IOException {
        if (reader.currentToken() == JsonToken.NULL) {
            throw new IOException("Expected a non-null encoded integer.");
        }
        return reader.getString();
    }
}
