package encode.booleannamespace.implementation;

import io.clientcore.core.serialization.json.JsonReader;
import io.clientcore.core.serialization.json.JsonToken;
import java.io.IOException;

/**
 * Shared implementation utilities.
 */
public final class ClientUtils {
    private ClientUtils() {
    }

    public static boolean readEncodedBoolean(JsonReader reader) throws IOException {
        if (reader.currentToken() != JsonToken.STRING) {
            throw new IOException("Expected a JSON string containing true or false.");
        }
        String value = reader.getString();
        if ("true".equalsIgnoreCase(value)) {
            return true;
        }
        if ("false".equalsIgnoreCase(value)) {
            return false;
        }
        throw new IOException("Expected the encoded boolean to be true or false.");
    }
}
