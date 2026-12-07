// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package tsptest.xmlunwrappedlists;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.azure.xml.XmlReader;
import java.lang.reflect.Constructor;
import java.lang.reflect.Field;
import java.lang.reflect.Modifier;
import java.util.List;
import javax.xml.stream.XMLStreamException;
import org.junit.jupiter.api.Test;
import tsptest.xmlunwrappedlists.models.WithRequired;
import tsptest.xmlunwrappedlists.models.WithoutRequired;

public class XmlUnwrappedListTests {
    @Test
    public void initializesFieldOnlyWhenDeserializationAppendsToIt() throws ReflectiveOperationException {
        Constructor<WithRequired> constructor = WithRequired.class.getDeclaredConstructor(String.class);
        constructor.setAccessible(true);
        Field withRequiredItems = WithRequired.class.getDeclaredField("items");
        assertFalse(Modifier.isFinal(withRequiredItems.getModifiers()));
        assertNull(constructor.newInstance("id").getItems());

        Field withoutRequiredItems = WithoutRequired.class.getDeclaredField("items");
        assertTrue(Modifier.isFinal(withoutRequiredItems.getModifiers()));
    }

    @Test
    public void deserializesOptionalItemsWithConstructorArguments() throws XMLStreamException {
        try (XmlReader reader
            = XmlReader.fromString("<WithRequired><id>id</id><Item>first</Item><Item>second</Item></WithRequired>")) {
            assertEquals(List.of("first", "second"), WithRequired.fromXml(reader).getItems());
        }
        try (XmlReader reader = XmlReader.fromString("<WithRequired><id>id</id></WithRequired>")) {
            assertEquals(List.of(), WithRequired.fromXml(reader).getItems());
        }
    }

    @Test
    public void deserializesOptionalItemsWithoutConstructorArguments() throws XMLStreamException {
        try (XmlReader reader
            = XmlReader.fromString("<WithoutRequired><Item>first</Item><Item>second</Item></WithoutRequired>")) {
            assertEquals(List.of("first", "second"), WithoutRequired.fromXml(reader).getItems());
        }
        try (XmlReader reader = XmlReader.fromString("<WithoutRequired/>")) {
            assertEquals(List.of(), WithoutRequired.fromXml(reader).getItems());
        }
    }
}
